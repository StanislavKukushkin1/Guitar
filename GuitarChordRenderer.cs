using System.Globalization;
using System.Text;
using UnityEngine;

public class GuitarChordRenderer : MonoBehaviour
{
    // ==========================================
    // DISPLAY CHORD
    // ==========================================

    // Совместимость со старым вызовом
    public void DisplayChord(string chordId)
    {
        DisplayChord(chordId, 0);
    }

    // Отображение аккорда с выбранной аппликатурой
    public void DisplayChord(string chordId, int voicingIndex)
    {
        DisplayChord(chordId, voicingIndex, true);
    }

    // Rhythm owns the right strip; other callers retain uniform chord lighting.
    public void DisplayChord(string chordId, int voicingIndex, bool updateRightHand)
    {
        if (GuitarLEDBLEController.Instance == null)
        {
            Debug.LogError(
                "GuitarChordRenderer: BLE controller is not available."
            );
            return;
        }

        ChordDatabase.Initialize();

        ChordDefinition chord = ChordDatabase.GetChord(chordId);

        if (chord == null)
        {
            Debug.LogWarning("Chord not found: " + chordId);
            return;
        }

        ChordVoicingData voicing =
            ChordDatabase.GetVoicing(chordId, voicingIndex);

        if (voicing == null)
        {
            Debug.LogWarning(
                $"Voicing not found: {chordId}, index {voicingIndex}"
            );
            return;
        }

        SendVoicing(chord, voicing, updateRightHand);
    }

    // ==========================================
    // CLEAR
    // ==========================================

    public void ClearChord()
    {
        if (GuitarLEDBLEController.Instance != null)
        {
            GuitarLEDBLEController.Instance.ClearStrip();
        }
    }

    // ==========================================
    // CONVERT VOICING TO LED COMMAND
    // ==========================================

    private void SendVoicing(
        ChordDefinition chord,
        ChordVoicingData voicing, bool updateRightHand)
    {
        if (voicing.positions == null)
        {
            Debug.LogError(
                "Voicing positions are null: " + chord.id
            );
            return;
        }

        // LED-гриф:
        // index 0 = толстая E (6 струна)
        // index 5 = тонкая E (1 струна)

        int rightMask = 0;
        int[] frets = new int[6];
        int[] fingers = new int[6];

        bool[] stringUsed = new bool[6];

        foreach (FretPosition position in voicing.positions)
        {
            if (position == null)
                continue;

            // В базе:
            // stringNumber 1 = тонкая E
            // stringNumber 6 = толстая E

            if (position.stringNumber < 1 ||
                position.stringNumber > 6)
            {
                Debug.LogError(
                    "Invalid string number: " +
                    position.stringNumber
                );
                return;
            }

            if (position.fret < -1 || position.fret > 15)
            {
                Debug.LogError(
                    "Invalid fret: " + position.fret
                );
                return;
            }

            // Перевод нумерации струны в порядок LED-грифа
            int index = 6 - position.stringNumber;

            if (stringUsed[index])
            {
                Debug.LogError(
                    "Duplicate string in voicing: " +
                    position.stringNumber
                );
                return;
            }

            stringUsed[index] = true;
            if (position.fret >= 0)
                rightMask |= 1 << (position.stringNumber - 1);

            // -1 = приглушённая струна
            //  0 = открытая струна
            //  1+ = лад
            frets[index] = Mathf.Max(0, position.fret);

            // Номер пальца берём из chords.json.
            // Открытая или приглушённая струна не имеет пальца.
            fingers[index] = position.fret > 0
                ? Mathf.Clamp(position.finger, 0, 4)
                : 0;
        }

        // Проверяем, что все 6 струн присутствуют
        for (int i = 0; i < 6; i++)
        {
            if (!stringUsed[i])
            {
                Debug.LogWarning(
                    $"Voicing {chord.id} does not contain " +
                    $"string index {i}. It will be sent as open."
                );
            }
        }

        StringBuilder command = new StringBuilder("C");

        // Сначала лады
        foreach (int fret in frets)
        {
            command.Append(
                fret.ToString("D2", CultureInfo.InvariantCulture)
            );
        }

        // Затем пальцы
        foreach (int finger in fingers)
        {
            command.Append(finger);
        }

        GuitarLEDBLEController.Instance.SendChordCommand(
            command.ToString()
        );
        if (updateRightHand) GuitarLEDBLEController.Instance.SetRightHand(rightMask);

        Debug.Log(
    $"Sent chord: {chord.displayName}, " +
    $"voicing: {voicing.voicingName}\n" +
    $"Frets: {string.Join(",", frets)}\n" +
    $"Fingers: {string.Join(",", fingers)}\n" +
    $"Command: {command}"
);
    }
}