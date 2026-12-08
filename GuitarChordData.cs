
using System;
using UnityEngine;

public enum GuitarFinger
{
    None = 0,
    Index = 1,
    Middle = 2,
    Ring = 3,
    Little = 4
}

[Serializable]
public class GuitarStringFingering
{
    [Range(0, 5)]
    public int stringIndex;

    [Tooltip("-1 = muted, 0 = open, 1-15 = fret")]
    [Range(-1, 15)]
    public int fret;

    public GuitarFinger finger;
}

[Serializable]
public class GuitarChordData
{
    public string chordName;
    public string description;

    // Six entries, ordered from the thickest to the thinnest string.
    public GuitarStringFingering[] strings =
        new GuitarStringFingering[6];
}
