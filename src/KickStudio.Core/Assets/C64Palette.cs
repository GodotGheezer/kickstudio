namespace KickStudio.Core.Assets;

/// <summary>The 16 C64 colours (the "Colodore" palette, close to a real PAL machine) as 0xRRGGBB.</summary>
public static class C64Palette
{
    public static readonly IReadOnlyList<uint> Rgb =
    [
        0x000000, 0xffffff, 0x813338, 0x75cec8, 0x8e3c97, 0x56ac4d, 0x2e2c9b, 0xedf171,
        0x8e5029, 0x553800, 0xc46c71, 0x4a4a4a, 0x7b7b7b, 0xa9ff9f, 0x706deb, 0xb2b2b2,
    ];

    public static readonly IReadOnlyList<string> Names =
    [
        "Black", "White", "Red", "Cyan", "Purple", "Green", "Blue", "Yellow",
        "Orange", "Brown", "Light red", "Dark grey", "Grey", "Light green", "Light blue", "Light grey",
    ];
}
