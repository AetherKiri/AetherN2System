using System;
using System.Numerics;
using System.Text;

namespace NitroSharp.Text;

/// <summary>Local glyph orientation for an @ font on a clockwise-rotated page.</summary>
internal static class VerticalGlyphOrientation
{
    public static bool IsUpright(Rune scalar)
    {
        int value = scalar.Value;
        // Brackets, long vowels and dashes take the page rotation. This gives
        // their vertical forms without requiring a second font or glyph atlas.
        if (IsOpeningBracket(value) || IsClosingBracket(value)
            || value is 0x30FC or 0x2014 or 0x2015 or 0x2026 or 0x2025)
            return false;

        return value is >= 0x2E80 and <= 0xA4CF
            or >= 0xAC00 and <= 0xD7AF
            or >= 0xF900 and <= 0xFAFF
            or >= 0xFE10 and <= 0xFE1F
            or >= 0xFE30 and <= 0xFE4F
            or >= 0xFF01 and <= 0xFF60
            or >= 0xFFE0 and <= 0xFFE6
            or >= 0x20000 and <= 0x323AF;
    }

    private static bool IsOpeningBracket(int value) => value is 0x3008 or 0x300A or 0x300C or 0x300E
        or 0x3010 or 0x3014 or 0x3016 or 0x3018 or 0x301A or 0xFF08 or 0xFF3B or 0xFF5B;

    private static bool IsClosingBracket(int value) => value is 0x3009 or 0x300B or 0x300D or 0x300F
        or 0x3011 or 0x3015 or 0x3017 or 0x3019 or 0x301B or 0xFF09 or 0xFF3D or 0xFF5D;

    public static bool NeedsTransform(Rune scalar)
        => IsUpright(scalar) || IsOpeningBracket(scalar.Value) || IsClosingBracket(scalar.Value);

    public static Matrix4x4 GetLocalTransform(Rune scalar, Vector2 position, in GlyphDimensions dimensions,
        float emSize, in VerticalMetrics metrics)
    {
        int value = scalar.Value;
        float inset = emSize * 0.15f;
        if (IsOpeningBracket(value))
        {
            float shift = MathF.Min(0, dimensions.Advance - inset - dimensions.Left - dimensions.Width);
            return Matrix4x4.CreateTranslation(shift, 0, 0);
        }
        if (IsClosingBracket(value))
        {
            float shift = MathF.Max(0, inset - dimensions.Left);
            return Matrix4x4.CreateTranslation(shift, 0, 0);
        }
        if (!IsUpright(scalar))
            return Matrix4x4.Identity;

        Vector2 center = position + new Vector2(dimensions.Width, dimensions.Height) * 0.5f;
        Matrix4x4 rotation = Matrix4x4.CreateRotationZ(-MathF.PI / 2, new Vector3(center, 0));
        bool cornerPunctuation = value is 0x3001 or 0x3002 or 0xFF0C or 0xFF0E;
        if (cornerPunctuation || value is 0xFF01 or 0xFF1A or 0xFF1B or 0xFF1F)
        {
            // The page turns local +X down the column and local -Y to its right.
            // Place punctuation inside its advance cell using its ink bounds.
            float cellStart = position.X - dimensions.Left;
            float columnCenter = position.Y + dimensions.Top - (metrics.Ascender + metrics.Descender) * 0.5f;
            Vector2 target = cornerPunctuation
                ? new Vector2(cellStart + inset + dimensions.Height * 0.5f, columnCenter - emSize * 0.25f)
                : new Vector2(cellStart + dimensions.Advance * 0.5f, columnCenter);
            rotation *= Matrix4x4.CreateTranslation(new Vector3(target - center, 0));
        }
        return rotation;
    }
}
