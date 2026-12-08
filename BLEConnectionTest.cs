
using UnityEngine;

public class BLEConnectionTest : MonoBehaviour
{
    private const string DeviceName = "GuitarLED";

    private const string ServiceUUID =
        "12345678-1234-1234-1234-1234567890ab";

    private string deviceId;
    private bool servicesRequested;

    private void Update()
    {
        if (servicesRequested || string.IsNullOrEmpty(deviceId))
            return;

        if (BLE4Unity.IsConnected(deviceId))
        {
            Debug.Log("GuitarLED connected!");

            BLE4Unity.ScanServices(deviceId);
            servicesRequested = true;
        }
    }

    public void SetDeviceId(string id)
    {
        deviceId = id;
        servicesRequested = false;
    }
}
