
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

public enum BLEConnectionState
{
    Disconnected,
    Searching,
    Found,
    Connecting,
    Authenticating,
    Connected,
    Error
}

public class GuitarLEDBLEController : MonoBehaviour
{
    public static GuitarLEDBLEController Instance { get; private set; }

    public BLEConnectionState CurrentState { get; private set; }
        = BLEConnectionState.Disconnected;

    public event Action<BLEConnectionState, string> StateChanged;

    [Header("ESP32")]
    [SerializeField] private string deviceName = "GuitarLED";
    [SerializeField]
    private string serviceUUID =
        "12345678-1234-1234-1234-1234567890ab";
    [SerializeField]
    private string characteristicUUID =
        "abcdefab-1234-1234-1234-abcdefabcdef";

    [Header("Authentication")]
    [SerializeField]
    private string sharedSecret =
        "3b853edd8910e09e44231bf6e6b29c187abcc575de619f6e20af077836d62acb";

    [Header("LED")]
    [SerializeField] private int ledCount = 90;

    [Header("Discovery")]
    [SerializeField] private float discoveryTimeout = 20f;
    [SerializeField] private int maxPollsPerFrame = 10;

    private enum Stage
    {
        Idle,
        ScanningDevices,
        Found,
        ScanningServices,
        ScanningCharacteristics,
        Authenticating,
        Ready
    }

    // ==========================================
    // CUSTOM FINGER COLORS & BRIGHTNESS
    // ==========================================

    public bool IsBLEReady
    {
        get
        {
            return stage == Stage.Ready &&
                   !string.IsNullOrEmpty(deviceId) &&
                   BLE4Unity.IsConnected(deviceId);
        }
    }

    public void SetFingerColor(int finger, Color color)
    {
        if (finger < 1 || finger > 4)
            return;

        int r = Mathf.RoundToInt(color.r * 255f);
        int g = Mathf.RoundToInt(color.g * 255f);
        int b = Mathf.RoundToInt(color.b * 255f);

        SendCommand($"FINGER{finger}:{r}:{g}:{b}");
    }

    public void SetBrightness(int percent)
    {
        percent = Mathf.Clamp(percent, 0, 100);
        SendCommand($"BRIGHTNESS:{percent}");
    }

    private Stage stage = Stage.Idle;

    private string deviceId = "";
    private string foundServiceUUID = "";
    private string foundCharacteristicUUID = "";

    private float stageStartTime;
    private bool scanStarted;
    private bool shuttingDown;
    private bool applicationSuspended;
    private float nextKeepAlive;

    private Task<AuthResult> authTask;
    private Task<OperationResult> commandTask;

    private readonly Queue<string> commandQueue =
        new Queue<string>();

    private const string LogPrefix = "[Guitar BLE] ";

    private class AuthResult
    {
        public bool Success;
        public string Message;
    }

    private class OperationResult
    {
        public bool Success;
        public string Message;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (transform.parent != null)
            transform.SetParent(null);

        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        SetState(
            BLEConnectionState.Disconnected,
            "ESP32: отключена"
        );
    }

    private void Update()
    {
        if (shuttingDown)
            return;

        switch (stage)
        {
            case Stage.ScanningDevices:
                ProcessDeviceScan();
                break;

            case Stage.ScanningServices:
                ProcessServiceScan();
                break;

            case Stage.ScanningCharacteristics:
                ProcessCharacteristicScan();
                break;

            case Stage.Authenticating:
                ProcessAuthentication();
                break;

            case Stage.Ready:
                if (!applicationSuspended && Time.realtimeSinceStartup >= nextKeepAlive && commandQueue.Count == 0 &&
                    (commandTask == null || commandTask.IsCompleted))
                {
                    nextKeepAlive = Time.realtimeSinceStartup + 1f;
                    SendCommand("PING");
                }
                ProcessCommandQueue();
                break;
        }

        // Не прерываем авторизацию тайм-аутом,
        // пока фоновая BLE-операция ещё выполняется.
        bool authStillRunning =
            stage == Stage.Authenticating &&
            authTask != null &&
            !authTask.IsCompleted;

        if (!authStillRunning &&
            stage != Stage.Idle &&
            stage != Stage.Ready &&
            stage != Stage.Found &&
            Time.unscaledTime - stageStartTime > discoveryTimeout)
        {
            Fail("Тайм-аут операции: " + stage);
        }
    }

    // --------------------------------------------------
    // PUBLIC CONNECTION METHODS
    // --------------------------------------------------

    public void StartSearch()
    {
        if (shuttingDown)
            return;

        if (stage != Stage.Idle)
            return;

        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            Fail("Не задан ключ авторизации.");
            return;
        }

        if (authTask != null || commandTask != null)
        {
            SetState(
                BLEConnectionState.Error,
                "Предыдущая BLE-операция ещё выполняется."
            );
            return;
        }

        commandQueue.Clear();

        deviceId = "";
        foundServiceUUID = "";
        foundCharacteristicUUID = "";

        StopScanSafely();

        try
        {
            BLE4Unity.StartDeviceScan();
            scanStarted = true;

            stage = Stage.ScanningDevices;
            stageStartTime = Time.unscaledTime;

            SetState(
                BLEConnectionState.Searching,
                "Поиск GuitarLED..."
            );
        }
        catch (Exception e)
        {
            Fail("Не удалось запустить поиск: " + e.Message);
        }
    }

    public void ConnectToFoundDevice()
    {
        if (stage != Stage.Found)
            return;

        if (string.IsNullOrEmpty(deviceId))
        {
            Fail("Не найден идентификатор ESP32.");
            return;
        }

        StartServiceDiscovery();
    }

    public void DisconnectFromDevice()
    {
        if (stage == Stage.Idle)
            return;

        if (authTask != null && !authTask.IsCompleted)
        {
            SetState(
                BLEConnectionState.Error,
                "Дождитесь завершения текущей BLE-операции."
            );
            return;
        }

        if (commandTask != null && !commandTask.IsCompleted)
        {
            SetState(
                BLEConnectionState.Error,
                "Дождитесь завершения отправки команды."
            );
            return;
        }

        DisconnectNativeDevice();
        ResetLocalState();

        SetState(
            BLEConnectionState.Disconnected,
            "ESP32 отключена."
        );
    }

    public void CheckConnection()
    {
        StartSearch();
    }

    // --------------------------------------------------
    // DEVICE DISCOVERY
    // --------------------------------------------------

    private void ProcessDeviceScan()
    {
        for (int i = 0; i < maxPollsPerFrame; i++)
        {
            BLE4Unity.DeviceUpdate device =
                new BLE4Unity.DeviceUpdate();

            BLE4Unity.ScanStatus result;

            try
            {
                result = BLE4Unity.PollDevice(
                    ref device,
                    false
                );
            }
            catch (Exception e)
            {
                Fail("Ошибка поиска BLE: " + e.Message);
                return;
            }

            if (result == BLE4Unity.ScanStatus.PROCESSING)
                return;

            if (result == BLE4Unity.ScanStatus.FINISHED)
            {
                StopScanSafely();

                if (string.IsNullOrEmpty(deviceId))
                    Fail("Устройство GuitarLED не найдено.");

                return;
            }

            if (result == BLE4Unity.ScanStatus.AVAILABLE &&
                string.Equals(
                    device.name,
                    deviceName,
                    StringComparison.OrdinalIgnoreCase))
            {
                deviceId = device.id;

                StopScanSafely();

                stage = Stage.Found;

                SetState(
                    BLEConnectionState.Found,
                    "Найдена ESP32. Нажми Подключить."
                );

                Debug.Log(
                    LogPrefix + "Найдена ESP32: " + deviceId
                );

                return;
            }
        }
    }

    // --------------------------------------------------
    // GATT SERVICE DISCOVERY
    // --------------------------------------------------

    private void StartServiceDiscovery()
    {
        stage = Stage.ScanningServices;
        stageStartTime = Time.unscaledTime;

        SetState(
            BLEConnectionState.Connecting,
            "Подключение. Поиск BLE-сервисов..."
        );

        try
        {
            BLE4Unity.ScanServices(deviceId);
        }
        catch (Exception e)
        {
            Fail("Ошибка ScanServices: " + e.Message);
        }
    }

    private void ProcessServiceScan()
    {
        for (int i = 0; i < maxPollsPerFrame; i++)
        {
            BLE4Unity.Service service =
                new BLE4Unity.Service();

            BLE4Unity.ScanStatus result;

            try
            {
                result = BLE4Unity.PollService(
                    ref service,
                    false
                );
            }
            catch (Exception e)
            {
                Fail("Ошибка чтения сервисов: " + e.Message);
                return;
            }

            if (result == BLE4Unity.ScanStatus.PROCESSING)
                return;

            if (result == BLE4Unity.ScanStatus.FINISHED)
            {
                Fail(
                    "Сервис ESP32 не найден. " +
                    BLE4Unity.GetLastError()
                );
                return;
            }

            if (result == BLE4Unity.ScanStatus.AVAILABLE &&
                UUIDMatches(service.uuid, serviceUUID))
            {
                foundServiceUUID = service.uuid;
                StartCharacteristicDiscovery();
                return;
            }
        }
    }

    // --------------------------------------------------
    // GATT CHARACTERISTIC DISCOVERY
    // --------------------------------------------------

    private void StartCharacteristicDiscovery()
    {
        stage = Stage.ScanningCharacteristics;
        stageStartTime = Time.unscaledTime;

        SetState(
            BLEConnectionState.Connecting,
            "Поиск BLE-характеристики..."
        );

        try
        {
            BLE4Unity.ScanCharacteristics(
                deviceId,
                foundServiceUUID
            );
        }
        catch (Exception e)
        {
            Fail("Ошибка ScanCharacteristics: " + e.Message);
        }
    }

    private void ProcessCharacteristicScan()
    {
        for (int i = 0; i < maxPollsPerFrame; i++)
        {
            BLE4Unity.Characteristic characteristic =
                new BLE4Unity.Characteristic();

            BLE4Unity.ScanStatus result;

            try
            {
                result = BLE4Unity.PollCharacteristic(
                    ref characteristic,
                    false
                );
            }
            catch (Exception e)
            {
                Fail("Ошибка чтения характеристики: " + e.Message);
                return;
            }

            if (result == BLE4Unity.ScanStatus.PROCESSING)
                return;

            if (result == BLE4Unity.ScanStatus.FINISHED)
            {
                Fail("BLE-характеристика ESP32 не найдена.");
                return;
            }

            if (result == BLE4Unity.ScanStatus.AVAILABLE &&
                UUIDMatches(
                    characteristic.uuid,
                    characteristicUUID))
            {
                foundCharacteristicUUID = characteristic.uuid;

                StartAuthentication();
                return;
            }
        }
    }

    // --------------------------------------------------
    // AUTHENTICATION
    // --------------------------------------------------

    private void StartAuthentication()
    {
        stage = Stage.Authenticating;
        stageStartTime = Time.unscaledTime;

        SetState(
            BLEConnectionState.Authenticating,
            "Проверка приложения..."
        );

        string currentDeviceId = deviceId;
        string currentServiceUUID = foundServiceUUID;
        string currentCharacteristicUUID = foundCharacteristicUUID;
        string currentDeviceName = deviceName;
        string currentSecret = sharedSecret;

        authTask = Task.Run(() =>
            AuthenticateBlocking(
                currentDeviceId,
                currentServiceUUID,
                currentCharacteristicUUID,
                currentDeviceName,
                currentSecret
            )
        );
    }

    private void ProcessAuthentication()
    {
        if (authTask == null || !authTask.IsCompleted)
            return;

        AuthResult result;

        try
        {
            result = authTask.Result;
        }
        catch (Exception e)
        {
            authTask = null;
            Fail("Ошибка фоновой авторизации: " + e.Message);
            return;
        }

        authTask = null;

        if (!result.Success)
        {
            Fail("Авторизация не пройдена: " + result.Message);
            return;
        }

        stage = Stage.Ready;
        SendSavedLedSettings();

        SetState(
            BLEConnectionState.Connected,
            "ESP32 подключена. Приложение авторизовано."
        );

        Debug.Log(LogPrefix + "Авторизация успешна.");
    }

    private void SendSavedLedSettings()
    {
        for (int finger = 1; finger <= 4; finger++)
        {
            string savedHex = PlayerPrefs.GetString("Finger" + finger, "");
            Color color = GetDefaultFingerColor(finger);

            if (!string.IsNullOrWhiteSpace(savedHex) &&
                ColorUtility.TryParseHtmlString("#" + savedHex, out Color savedColor))
            {
                color = savedColor;
            }

            SetFingerColor(finger, color);
        }

        int brightness = Mathf.RoundToInt(
            PlayerPrefs.GetFloat("GuitarLED_Brightness", 70f)
        );
        SetBrightness(brightness);
    }

    private static Color GetDefaultFingerColor(int finger)
    {
        switch (finger)
        {
            case 1: return new Color(0.16f, 0.47f, 1f);
            case 2: return new Color(0.13f, 0.73f, 0.47f);
            case 3: return new Color(0.95f, 0.79f, 0.16f);
            case 4: return new Color(0.94f, 0.27f, 0.27f);
            default: return Color.white;
        }
    }

    private static AuthResult AuthenticateBlocking(
        string currentDeviceId,
        string currentServiceUUID,
        string currentCharacteristicUUID,
        string currentDeviceName,
        string currentSecret)
    {
        try
        {
            string clientNonce = CreateNonce();

            WriteBlocking(
                currentDeviceId,
                currentServiceUUID,
                currentCharacteristicUUID,
                "HELLO:" + clientNonce
            );

            byte[] response;

            if (!BLE4Unity.Read(
                currentDeviceId,
                currentServiceUUID,
                currentCharacteristicUUID,
                out response))
            {
                throw new Exception(
                    "Не удалось прочитать CHALLENGE. " +
                    BLE4Unity.GetLastError()
                );
            }

            string challenge =
                Encoding.UTF8.GetString(response).Trim();

            if (!challenge.StartsWith(
                "CHALLENGE:",
                StringComparison.Ordinal))
            {
                throw new Exception(
                    "Неверный ответ ESP32: " + challenge
                );
            }

            string serverNonce =
                challenge.Substring("CHALLENGE:".Length);

            string message =
                currentDeviceName + "|" +
                clientNonce + "|" +
                serverNonce;

            string proof =
                ComputeHmacHex(currentSecret, message);

            WriteBlocking(
                currentDeviceId,
                currentServiceUUID,
                currentCharacteristicUUID,
                "AUTH:" + proof
            );

            if (!BLE4Unity.Read(
                currentDeviceId,
                currentServiceUUID,
                currentCharacteristicUUID,
                out response))
            {
                throw new Exception(
                    "Не удалось прочитать результат авторизации. " +
                    BLE4Unity.GetLastError()
                );
            }

            string authResponse =
                Encoding.UTF8.GetString(response).Trim();

            if (authResponse != "AUTH_OK")
            {
                throw new Exception(
                    "ESP32 отклонила авторизацию: " + authResponse
                );
            }

            return new AuthResult
            {
                Success = true,
                Message = "AUTH_OK"
            };
        }
        catch (Exception e)
        {
            return new AuthResult
            {
                Success = false,
                Message = e.Message
            };
        }
    }

    private static void WriteBlocking(
        string currentDeviceId,
        string currentServiceUUID,
        string currentCharacteristicUUID,
        string command)
    {
        byte[] data = Encoding.UTF8.GetBytes(command);

        bool result = BLE4Unity.Write(
            currentDeviceId,
            currentServiceUUID,
            currentCharacteristicUUID,
            data,
            true
        );

        if (!result)
        {
            throw new Exception(
                "BLE-запись не выполнена (" + command + "). " +
                BLE4Unity.GetLastError()
            );
        }
    }

    private static string CreateNonce()
    {
        byte[] nonce = new byte[16];

        using (RandomNumberGenerator rng =
               RandomNumberGenerator.Create())
        {
            rng.GetBytes(nonce);
        }

        return BitConverter.ToString(nonce)
            .Replace("-", "")
            .ToLowerInvariant();
    }

    private static string ComputeHmacHex(
        string key,
        string message)
    {
        using (HMACSHA256 hmac =
               new HMACSHA256(Encoding.UTF8.GetBytes(key)))
        {
            byte[] hash = hmac.ComputeHash(
                Encoding.UTF8.GetBytes(message)
            );

            return BitConverter.ToString(hash)
                .Replace("-", "")
                .ToLowerInvariant();
        }
    }

    // --------------------------------------------------
    // LED COMMANDS
    // --------------------------------------------------

    public void TurnLEDOn()
    {
        SendCommand("ON");
    }

    public void TurnLEDOff()
    {
        SendCommand("OFF");
    }

    // String 1 (thin E) is bit 0; string 6 is bit 5.
    // mode: 0 = solid, 1 = down, 2 = up.
    public void SetRightHand(int stringMask, int mode = 0)
    {
        if (stringMask < 0 || stringMask > 63 || mode < 0 || mode > 2)
            return;
        SendCommand($"RH:{stringMask}:{mode}");
    }

    public void SetRightHandColor(int red, int green, int blue)
    {
        SendCommand($"RHCOLOR:{ClampColor(red)}:{ClampColor(green)}:{ClampColor(blue)}");
    }

    public void SetRightHandBrightness(int percent)
    {
        SendCommand($"RHBRIGHTNESS:{Mathf.Clamp(percent, 0, 100)}");
    }

    public void ClearStrip()
    {
        SendCommand("CLEAR");
    }

    public void SetStripLED(
        int index,
        int red,
        int green,
        int blue)
    {
        if (index < 0 || index >= ledCount)
        {
            Debug.LogWarning(
                LogPrefix + "Неверный индекс LED: " + index
            );
            return;
        }

        SendCommand(
            $"LED:{index}:{ClampColor(red)}:" +
            $"{ClampColor(green)}:{ClampColor(blue)}"
        );
    }

    public void SetAllLEDs(int red, int green, int blue)
    {
        SendCommand(
            $"ALL:{ClampColor(red)}:" +
            $"{ClampColor(green)}:{ClampColor(blue)}"
        );
    }

    public void SetFretString(
        int fret,
        int stringIndex,
        int red,
        int green,
        int blue)
    {
        if (fret < 1 || fret > 15)
            return;

        if (stringIndex < 0 || stringIndex > 5)
            return;

        int ledIndex = (fret - 1) * 6 + stringIndex;

        SetStripLED(ledIndex, red, green, blue);
    }

    public void SendChordCommand(string command)
    {
        if (string.IsNullOrEmpty(command))
            return;

        if (command.Length != 19 || command[0] != 'C')
        {
            Debug.LogWarning(
                LogPrefix + "Неверный формат команды аккорда."
            );
            return;
        }

        SendCommand(command);
    }

    public void TestRedLED()
    {
        SetStripLED(12, 255, 0, 0);
    }

    public void TestGreenLED()
    {
        SetStripLED(20, 0, 255, 0);
    }

    public void TestBlueStrip()
    {
        SetAllLEDs(0, 0, 255);
    }

    public void TestWhiteStrip()
    {
        SetAllLEDs(255, 255, 255);
    }

    private static int ClampColor(int value)
    {
        return Mathf.Clamp(value, 0, 255);
    }

    // --------------------------------------------------
    // COMMAND QUEUE
    // --------------------------------------------------

    private void SendCommand(string command)
    {
        if (shuttingDown) return;
        if (stage != Stage.Ready)
        {
            Debug.LogWarning(
                LogPrefix + "Сначала подключи ESP32."
            );
            return;
        }

        commandQueue.Enqueue(command);

        ProcessCommandQueue();
    }

    private void ProcessCommandQueue()
    {
        if (commandTask != null)
        {
            if (!commandTask.IsCompleted)
                return;

            OperationResult previousResult;

            try
            {
                previousResult = commandTask.Result;
            }
            catch (Exception e)
            {
                commandTask = null;

                Debug.LogError(
                    LogPrefix + "Ошибка отправки: " + e.Message
                );

                return;
            }

            commandTask = null;

            if (!previousResult.Success)
            {
                Debug.LogError(
                    LogPrefix + "Ошибка команды: " +
                    previousResult.Message
                );

                commandQueue.Clear();

                ResetConnectionAfterCommandFailure(
                    previousResult.Message
                );

                return;
            }
        }

        if (commandTask != null || commandQueue.Count == 0)
            return;

        string command = commandQueue.Dequeue();

        string currentDeviceId = deviceId;
        string currentServiceUUID = foundServiceUUID;
        string currentCharacteristicUUID = foundCharacteristicUUID;

        commandTask = Task.Run(() =>
        {
            try
            {
                WriteBlocking(
                    currentDeviceId,
                    currentServiceUUID,
                    currentCharacteristicUUID,
                    command
                );

                return new OperationResult
                {
                    Success = true,
                    Message = "OK"
                };
            }
            catch (Exception e)
            {
                return new OperationResult
                {
                    Success = false,
                    Message = e.Message
                };
            }
        });
    }

    private void ResetConnectionAfterCommandFailure(string message)
    {
        DisconnectNativeDevice();
        ResetLocalState();

        SetState(
            BLEConnectionState.Error,
            "Потеря связи или ошибка BLE: " + message
        );
    }

    // --------------------------------------------------
    // RESET / ERROR / CLEANUP
    // --------------------------------------------------

    private void Fail(string message)
    {
        StopScanSafely();

        if (stage != Stage.Idle)
            DisconnectNativeDevice();

        ResetLocalState();

        SetState(
            BLEConnectionState.Error,
            message
        );

        Debug.LogError(LogPrefix + message);
    }

    private void ResetLocalState()
    {
        stage = Stage.Idle;

        deviceId = "";
        foundServiceUUID = "";
        foundCharacteristicUUID = "";

        commandQueue.Clear();

        stageStartTime = 0f;
    }

    private void DisconnectNativeDevice()
    {
        StopScanSafely();

        if (string.IsNullOrEmpty(deviceId))
            return;

        try
        {
            BLE4Unity.DisconnectDevice(deviceId);
        }
        catch (Exception e)
        {
            Debug.LogWarning(
                LogPrefix + "Ошибка отключения: " + e.Message
            );
        }
    }

    private void StopScanSafely()
    {
        if (!scanStarted)
            return;

        try
        {
            BLE4Unity.StopDeviceScan();
        }
        catch (Exception e)
        {
            Debug.LogWarning(
                LogPrefix + "Stop scan: " + e.Message
            );
        }

        scanStarted = false;
    }

    private void SetState(
        BLEConnectionState newState,
        string message)
    {
        CurrentState = newState;

        Debug.Log(LogPrefix + message);

        StateChanged?.Invoke(newState, message);
    }

    private static bool UUIDMatches(string a, string b)
    {
        return string.Equals(
            NormalizeUUID(a),
            NormalizeUUID(b),
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static string NormalizeUUID(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return value.Trim()
            .Trim('{', '}')
            .Replace("-", "");
    }

    private void OnApplicationQuit()
    {
        if (Instance != this) return;
        shuttingDown = true;
        commandQueue.Clear();

        StopScanSafely();

        if ((authTask == null || authTask.IsCompleted) &&
            (commandTask == null || commandTask.IsCompleted))
        {
            try
            {
                BLE4Unity.Quit();
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    LogPrefix + "BLE Quit: " + e.Message
                );
            }
        }
    }

    private void OnApplicationPause(bool suspended)
    {
        if (Instance != this) return;
        applicationSuspended = suspended;
        if (suspended && stage == Stage.Ready && !shuttingDown)
        {
            commandQueue.Clear();
            SendCommand("OFF");
        }
        else nextKeepAlive = 0;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        shuttingDown = true;
        commandQueue.Clear();
        if (Instance == this)
            Instance = null;

        StopScanSafely();

        if ((authTask == null || authTask.IsCompleted) &&
            (commandTask == null || commandTask.IsCompleted))
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                try
                {
                    BLE4Unity.DisconnectDevice(deviceId);
                }
                catch { }
            }
        }
    }
}
