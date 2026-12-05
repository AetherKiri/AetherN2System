using System;
using System.Numerics;
using System.Text;
using NitroSharp.Text;
using Xunit;

namespace NitroSharp.Tests;

public sealed class VerticalGlyphOrientationTests
{
    private static readonly VerticalMetrics s_metrics = new(24, -6, 30);

    [Theory]
    [InlineData("村", true)]
    [InlineData("あ", true)]
    [InlineData("１", true)]
    [InlineData("。", true)]
    [InlineData("𠮷", true)]
    [InlineData("A", false)]
    [InlineData("1", false)]
    [InlineData("「", false)]
    [InlineData("」", false)]
    [InlineData("ー", false)]
    [InlineData("…", false)]
    public void MixedTextUsesItsVerticalOrientation(string text, bool upright)
        => Assert.Equal(upright, VerticalGlyphOrientation.IsUpright(Rune.GetRuneAt(text, 0)));

    [Fact]
    public void CjkStaysUprightAndCenteredAfterPageRotation()
    {
        var position = new Vector2(14, 31);
        var dimensions = new GlyphDimensions(18, 2, 20, 24, 24);
        Vector2 center = position + new Vector2(dimensions.Width, dimensions.Height) / 2;
        Matrix4x4 page = Matrix4x4.CreateRotationZ(MathF.PI / 2)
            * Matrix4x4.CreateTranslation(575, 55, 0);
        Matrix4x4 local = VerticalGlyphOrientation.GetLocalTransform(new Rune('村'), position, dimensions, 24, s_metrics);
        Matrix4x4 combined = local * page;

        Near(Vector2.UnitX, Vector2.TransformNormal(Vector2.UnitX, combined));
        Near(Vector2.UnitY, Vector2.TransformNormal(Vector2.UnitY, combined));
        Near(Vector2.Transform(center, page), Vector2.Transform(center, combined));
    }

    [Fact]
    public void LatinEllipsesAndLongVowelsFollowThePageRotation()
    {
        Matrix4x4 page = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        var dimensions = new GlyphDimensions(18, 2, 12, 24, 20);
        foreach (char character in "ABC12!?…ー")
        {
            Matrix4x4 local = VerticalGlyphOrientation.GetLocalTransform(new Rune(character),
                Vector2.Zero, dimensions, 20, s_metrics);
            Assert.Equal(Matrix4x4.Identity, local);
            Near(Vector2.UnitY, Vector2.TransformNormal(Vector2.UnitX, local * page));
        }
    }

    [Theory]
    [InlineData('、')]
    [InlineData('。')]
    [InlineData('，')]
    [InlineData('．')]
    public void SmallPunctuationSitsInsideTheUpperRightOfItsCell(char character)
    {
        var dimensions = new GlyphDimensions(5, 1, 6, 6, 20);
        var position = new Vector2(21, -5);
        Matrix4x4 local = VerticalGlyphOrientation.GetLocalTransform(new Rune(character),
            position, dimensions, 20, s_metrics);
        Near(new Vector2(26, -14), Vector2.Transform(position + new Vector2(3, 3), local));
    }

    [Theory]
    [InlineData('？', 0, 10)]
    [InlineData('！', 3, 4)]
    [InlineData('：', 3, 4)]
    [InlineData('；', 2, 5)]
    public void FullwidthPunctuationUsesTheCellCenterWithEitherBearing(char character, int left, int width)
    {
        var dimensions = new GlyphDimensions(16, left, (uint)width, 16, 20);
        var position = new Vector2(20 + left, -16);
        Matrix4x4 local = VerticalGlyphOrientation.GetLocalTransform(new Rune(character),
            position, dimensions, 20, s_metrics);
        Near(new Vector2(30, -9), Vector2.Transform(position + new Vector2(width / 2f, 8), local));
    }

    [Theory]
    [InlineData('「', 13, 10)]
    [InlineData('」', 0, 3)]
    public void CornerBracketsKeepTheirRotationAndLeaveSpaceAtTheCellEdge(char character, int left, int expected)
    {
        var dimensions = new GlyphDimensions(18, left, 7, 14, 20);
        var position = new Vector2(20 + left, -18);
        Matrix4x4 local = VerticalGlyphOrientation.GetLocalTransform(new Rune(character),
            position, dimensions, 20, s_metrics);
        Near(new Vector2(20 + expected, -18), Vector2.Transform(position, local));
        Near(Vector2.UnitX, Vector2.TransformNormal(Vector2.UnitX, local));
    }

    private static void Near(Vector2 expected, Vector2 actual)
        => Assert.True(Vector2.Distance(expected, actual) < .001f, $"Expected {expected}, got {actual}.");
}
