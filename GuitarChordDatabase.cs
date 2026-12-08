
using System.Collections.Generic;
using UnityEngine;

public class GuitarChordDatabase : MonoBehaviour
{
    private readonly Dictionary<string, GuitarChordData> chords =
        new Dictionary<string, GuitarChordData>();

    public IEnumerable<string> ChordNames => chords.Keys;

    private void Awake()
    {
        BuildDatabase();
    }

    public bool TryGetChord(string chordName, out GuitarChordData chord)
    {
        return chords.TryGetValue(chordName, out chord);
    }

    private void BuildDatabase()
    {
        chords.Clear();

        AddChord("Em", "E minor",
            new[] { 0, 2, 2, 0, 0, 0 },
            new[] {
                GuitarFinger.None, GuitarFinger.Middle,
                GuitarFinger.Ring, GuitarFinger.None,
                GuitarFinger.None, GuitarFinger.None
            });

        AddChord("Am", "A minor",
            new[] { -1, 0, 2, 2, 1, 0 },
            new[] {
                GuitarFinger.None, GuitarFinger.None,
                GuitarFinger.Middle, GuitarFinger.Ring,
                GuitarFinger.Index, GuitarFinger.None
            });

        AddChord("C", "C major",
            new[] { -1, 3, 2, 0, 1, 0 },
            new[] {
                GuitarFinger.None, GuitarFinger.Ring,
                GuitarFinger.Middle, GuitarFinger.None,
                GuitarFinger.Index, GuitarFinger.None
            });

        AddChord("G", "G major",
            new[] { 3, 2, 0, 0, 0, 3 },
            new[] {
                GuitarFinger.Middle, GuitarFinger.Index,
                GuitarFinger.None, GuitarFinger.None,
                GuitarFinger.None, GuitarFinger.Little
            });

        AddChord("D", "D major",
            new[] { -1, -1, 0, 2, 3, 2 },
            new[] {
                GuitarFinger.None, GuitarFinger.None,
                GuitarFinger.None, GuitarFinger.Index,
                GuitarFinger.Ring, GuitarFinger.Middle
            });

        AddChord("A", "A major",
            new[] { -1, 0, 2, 2, 2, 0 },
            new[] {
                GuitarFinger.None, GuitarFinger.None,
                GuitarFinger.Index, GuitarFinger.Middle,
                GuitarFinger.Ring, GuitarFinger.None
            });

        AddChord("E", "E major",
            new[] { 0, 2, 2, 1, 0, 0 },
            new[] {
                GuitarFinger.None, GuitarFinger.Middle,
                GuitarFinger.Ring, GuitarFinger.Index,
                GuitarFinger.None, GuitarFinger.None
            });

        AddChord("Dm", "D minor",
            new[] { -1, -1, 0, 2, 3, 1 },
            new[] {
                GuitarFinger.None, GuitarFinger.None,
                GuitarFinger.None, GuitarFinger.Middle,
                GuitarFinger.Ring, GuitarFinger.Index
            });

        AddChord("F", "F major",
            new[] { 1, 3, 3, 2, 1, 1 },
            new[] {
                GuitarFinger.Index, GuitarFinger.Ring,
                GuitarFinger.Little, GuitarFinger.Middle,
                GuitarFinger.Index, GuitarFinger.Index
            });

        AddChord("B", "B major",
            new[] { -1, 2, 4, 4, 4, 2 },
            new[] {
                GuitarFinger.None, GuitarFinger.Index,
                GuitarFinger.Ring, GuitarFinger.Little,
                GuitarFinger.Middle, GuitarFinger.Index
            });

        AddChord("Cm", "C minor",
            new[] { -1, 3, 5, 5, 4, 3 },
            new[] {
                GuitarFinger.None, GuitarFinger.Index,
                GuitarFinger.Ring, GuitarFinger.Little,
                GuitarFinger.Middle, GuitarFinger.Index
            });

        AddChord("Fm", "F minor",
            new[] { 1, 3, 3, 1, 1, 1 },
            new[] {
                GuitarFinger.Index, GuitarFinger.Ring,
                GuitarFinger.Little, GuitarFinger.Index,
                GuitarFinger.Index, GuitarFinger.Index
            });

        AddChord("Gm", "G minor",
            new[] { 3, 5, 5, 3, 3, 3 },
            new[] {
                GuitarFinger.Index, GuitarFinger.Ring,
                GuitarFinger.Little, GuitarFinger.Index,
                GuitarFinger.Index, GuitarFinger.Index
            });

        AddChord("Bm", "B minor",
            new[] { -1, 2, 4, 4, 3, 2 },
            new[] {
                GuitarFinger.None, GuitarFinger.Index,
                GuitarFinger.Ring, GuitarFinger.Little,
                GuitarFinger.Middle, GuitarFinger.Index
            });
    }

    private void AddChord(
        string name,
        string description,
        int[] frets,
        GuitarFinger[] fingers)
    {
        var chord = new GuitarChordData
        {
            chordName = name,
            description = description,
            strings = new GuitarStringFingering[6]
        };

        for (int i = 0; i < 6; i++)
        {
            chord.strings[i] = new GuitarStringFingering
            {
                stringIndex = i,
                fret = frets[i],
                finger = frets[i] > 0
                    ? fingers[i]
                    : GuitarFinger.None
            };
        }

        chords[name] = chord;
    }
}
