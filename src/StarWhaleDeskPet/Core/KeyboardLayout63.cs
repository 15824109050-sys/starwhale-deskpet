namespace StarWhaleDeskPet.Core;

public enum KeyCapAccent
{
    Normal = 0,
    Modifier = 1,
    AccentA = 2,
    AccentB = 3,
    Space = 4,
    Arrow = 5
}

public readonly record struct KeyCapSpec(
    int Index,
    int Row,
    string Label,
    float WidthUnits,
    InputZoneKind Zone,
    KeyCapAccent Accent);

/// <summary>
/// Five-row, 63-key compact layout with a number row, QWERTY keys, space bar, and arrows.
/// Shared by the native scan-code mapper and the SkiaSharp keyboard renderer.
/// </summary>
public static class KeyboardLayout63
{
    public const int SpaceKeyIndex = 57;

    public static readonly KeyCapSpec[] Keys =
    [
        // Row 0 (0..13): Esc, 1..0, -, =, Back (total width 15.0u)
        new(0,  0, "Esc",  1.15f, InputZoneKind.LeftKeys,   KeyCapAccent.Modifier),
        new(1,  0, "1",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(2,  0, "2",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(3,  0, "3",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(4,  0, "4",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(5,  0, "5",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(6,  0, "6",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(7,  0, "7",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(8,  0, "8",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(9,  0, "9",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(10, 0, "0",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(11, 0, "-",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(12, 0, "=",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(13, 0, "Back", 1.85f, InputZoneKind.RightKeys,  KeyCapAccent.Modifier),

        // Row 1 (14..27): Tab, Q..P, [, ], \ (total width 15.0u)
        new(14, 1, "Tab",  1.45f, InputZoneKind.LeftKeys,   KeyCapAccent.Modifier),
        new(15, 1, "Q",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(16, 1, "W",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.AccentA),
        new(17, 1, "E",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(18, 1, "R",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(19, 1, "T",    1.00f, InputZoneKind.LeftKeys,   KeyCapAccent.Normal),
        new(20, 1, "Y",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(21, 1, "U",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(22, 1, "I",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(23, 1, "O",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(24, 1, "P",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(25, 1, "[",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(26, 1, "]",    1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),
        new(27, 1, "\\",   1.55f, InputZoneKind.RightKeys,  KeyCapAccent.Normal),

        // Row 2 (28..40): Caps, A..L, ;, ', Enter (total width 15.0u)
        new(28, 2, "Caps",  1.75f, InputZoneKind.LeftKeys,  KeyCapAccent.Modifier),
        new(29, 2, "A",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.AccentA),
        new(30, 2, "S",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.AccentB),
        new(31, 2, "D",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.AccentA),
        new(32, 2, "F",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(33, 2, "G",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.AccentB),
        new(34, 2, "H",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(35, 2, "J",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(36, 2, "K",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(37, 2, "L",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(38, 2, ";",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(39, 2, "'",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(40, 2, "Enter", 2.25f, InputZoneKind.RightKeys, KeyCapAccent.Modifier),

        // Row 3 (41..53): Shift, Z..M, ,, ., /, Shift, Up (total width 15.0u)
        new(41, 3, "Shift", 2.15f, InputZoneKind.LeftKeys,  KeyCapAccent.Modifier),
        new(42, 3, "Z",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(43, 3, "X",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(44, 3, "C",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(45, 3, "V",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(46, 3, "B",     1.00f, InputZoneKind.LeftKeys,  KeyCapAccent.Normal),
        new(47, 3, "N",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(48, 3, "M",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(49, 3, ",",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(50, 3, ".",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(51, 3, "/",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Normal),
        new(52, 3, "Shift", 1.85f, InputZoneKind.RightKeys, KeyCapAccent.Modifier),
        new(53, 3, "↑",     1.00f, InputZoneKind.RightKeys, KeyCapAccent.Arrow),

        // Row 4 (54..62): Ctrl, Win, Alt, Space, Alt, Fn, Left, Down, Right (total width 15.0u)
        new(54, 4, "Ctrl",  1.25f, InputZoneKind.LeftKeys,   KeyCapAccent.Modifier),
        new(55, 4, "Win",   1.25f, InputZoneKind.LeftKeys,   KeyCapAccent.Modifier),
        new(56, 4, "Alt",   1.25f, InputZoneKind.LeftKeys,   KeyCapAccent.Modifier),
        new(57, 4, "Space",  6.15f, InputZoneKind.CenterKeys, KeyCapAccent.Space),
        new(58, 4, "Alt",   1.05f, InputZoneKind.RightKeys,  KeyCapAccent.Modifier),
        new(59, 4, "Fn",    1.05f, InputZoneKind.RightKeys,  KeyCapAccent.Modifier),
        new(60, 4, "←",     1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Arrow),
        new(61, 4, "↓",     1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Arrow),
        new(62, 4, "→",     1.00f, InputZoneKind.RightKeys,  KeyCapAccent.Arrow),
    ];

    public static bool IsValidIndex(int index) => (uint)index < (uint)Keys.Length;
}
