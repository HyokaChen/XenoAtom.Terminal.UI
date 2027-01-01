// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Terminal.UI.Tests;

/// <summary>
/// Tests for <see cref="CellBuffer.AlignToGlyphBoundaries"/>, the alignment that keeps
/// <see cref="CellBuffer.ClearCurrentClip"/> from clearing a cell it will never repaint.
/// </summary>
[TestClass]
public sealed class DirtyRectWideGlyphTests
{
    /// <summary>
    /// A wide glyph sitting on the left edge of the dirty rect: the rect starts on the continuation
    /// cell, so the lead one column to the left is outside. Without the alignment that lead is
    /// cleared (as the continuation halo) and never repainted, leaving a permanent 1-cell block of
    /// the base background.
    /// </summary>
    [TestMethod]
    public void LeftEdge_OnContinuation_ExpandsToIncludeLead()
    {
        var buffer = new CellBuffer(10, 1);
        buffer.Clear(Style.None);
        // Column 2 is a wide lead, column 3 its continuation.
        buffer.SetCell(2, 0, new Rune('中'), Style.None);

        var rect = new Rectangle(3, 0, 2, 1);
        var aligned = buffer.AlignToGlyphBoundaries(rect);

        Assert.AreEqual(2, aligned.X, "the lead of the wide glyph must be inside the rect");
        Assert.AreEqual(3, aligned.Width, "the rect must still cover its original columns");
    }

    /// <summary>
    /// The mirror case: the rect ends just before a continuation cell, so the wide lead is the last
    /// column inside and its continuation is outside.
    /// </summary>
    [TestMethod]
    public void RightEdge_BeforeContinuation_ExpandsToIncludeContinuation()
    {
        var buffer = new CellBuffer(10, 1);
        buffer.Clear(Style.None);
        // Column 3 is a wide lead, column 4 its continuation.
        buffer.SetCell(3, 0, new Rune('中'), Style.None);

        var rect = new Rectangle(1, 0, 3, 1); // covers columns 1..3, right edge exclusive at 4
        var aligned = buffer.AlignToGlyphBoundaries(rect);

        Assert.AreEqual(4, aligned.Width, "the continuation of the wide glyph must be inside the rect");
    }

    /// <summary>
    /// The alignment must be inert when the boundary does not cut a glyph, so the common case keeps
    /// its exact rectangle and does not pay for a wider repaint.
    /// </summary>
    [TestMethod]
    public void NarrowGlyphBoundary_LeavesRectangleUnchanged()
    {
        var buffer = new CellBuffer(10, 1);
        buffer.Clear(Style.None);
        buffer.SetCell(0, 0, new Rune('a'), Style.None);
        buffer.SetCell(4, 0, new Rune('b'), Style.None);

        var rect = new Rectangle(2, 0, 2, 1);
        var aligned = buffer.AlignToGlyphBoundaries(rect);

        Assert.AreEqual(rect, aligned);
    }

    /// <summary>
    /// The alignment is per row: a glyph straddling the boundary on any row of the rect forces the
    /// expansion, because the rect covers all of them.
    /// </summary>
    [TestMethod]
    public void StraddlingGlyph_OnAnyRow_Expands()
    {
        var buffer = new CellBuffer(10, 3);
        buffer.Clear(Style.None);
        // Row 2 (middle) has a glyph straddling the left edge at column 3.
        buffer.SetCell(2, 1, new Rune('中'), Style.None);

        var rect = new Rectangle(3, 0, 2, 3);
        var aligned = buffer.AlignToGlyphBoundaries(rect);

        Assert.AreEqual(2, aligned.X);
        Assert.AreEqual(3, aligned.Width);
    }

    /// <summary>
    /// A degenerate rectangle is returned as-is rather than being expanded into something invalid.
    /// </summary>
    [TestMethod]
    public void EmptyRectangle_IsReturnedUnchanged()
    {
        var buffer = new CellBuffer(10, 1);
        buffer.Clear(Style.None);
        buffer.SetCell(2, 0, new Rune('中'), Style.None);

        var rect = new Rectangle(3, 0, 0, 0);
        var aligned = buffer.AlignToGlyphBoundaries(rect);

        Assert.AreEqual(rect, aligned);
    }

    /// <summary>
    /// An edge already at the screen border must not be pushed out of the buffer.
    /// </summary>
    [TestMethod]
    public void EdgeAtScreenBorder_IsNotExpandedPastBuffer()
    {
        var buffer = new CellBuffer(4, 1);
        buffer.Clear(Style.None);
        // Wide glyph occupying the last two columns; the continuation is the final column.
        buffer.SetCell(2, 0, new Rune('中'), Style.None);

        var aligned = buffer.AlignToGlyphBoundaries(new Rectangle(3, 0, 1, 1));

        Assert.AreEqual(2, aligned.X);
        Assert.IsTrue(aligned.Right <= buffer.Width, $"rect must stay inside the buffer, got {aligned}");
    }

    /// <summary>
    /// A rectangle coming from a caller is clamped to the buffer in 64 bits, so a region that starts
    /// outside or is wider than the screen cannot overflow into a negative width.
    /// </summary>
    [TestMethod]
    public void RectangleOutsideTheBuffer_IsClamped()
    {
        var buffer = new CellBuffer(6, 2);
        buffer.Clear(Style.None);
        buffer.SetCell(4, 1, new Rune('中'), Style.None);

        // The region ends on the continuation of the glyph on the last row once clamped to the buffer.
        var aligned = buffer.AlignToGlyphBoundaries(new Rectangle(-3, -4, 8, int.MaxValue));

        Assert.AreEqual(new Rectangle(0, 0, 6, 2), aligned);
    }

    /// <summary>
    /// The invariant the whole alignment exists for: with a clip aligned to glyph boundaries,
    /// clearing it never modifies a cell outside the clip. Every rectangle of a row holding wide
    /// glyphs is swept, because a single missed side is a permanent artifact on screen.
    /// </summary>
    [TestMethod]
    public void ClearInsideAlignedClip_NeverTouchesCellsOutsideIt()
    {
        const int width = 10;
        var buffer = new CellBuffer(width, 1);

        for (var left = 0; left < width; left++)
        {
            for (var span = 1; left + span <= width; span++)
            {
                buffer.Clear(Style.None);
                buffer.WriteText(0, 0, "中文a字", Style.None);
                var reference = buffer.UnsafeScalars.ToArray();
                var referenceStyles = buffer.UnsafeCells.ToArray();

                var rect = new Rectangle(left, 0, span, 1);
                var aligned = buffer.AlignToGlyphBoundaries(rect);
                var because = $"clearing {aligned} of {rect}";

                buffer.PushClip(aligned);
                buffer.ClearCurrentClip(Style.None);
                buffer.PopClip();

                for (var x = 0; x < width; x++)
                {
                    if (aligned.Contains(x, 0))
                    {
                        continue;
                    }

                    Assert.AreEqual(reference[x], buffer.UnsafeScalars[x], $"{because} changed the glyph at column {x}");
                    Assert.AreEqual(referenceStyles[x], buffer.UnsafeCells[x], $"{because} changed the style at column {x}");
                }
            }
        }
    }

    /// <summary>
    /// End-to-end over every rectangle of the screen: a dirty pass repainting a region must leave
    /// the buffer cell-for-cell identical to a full pass. Any difference is the artifact the
    /// alignment exists to prevent — a cell a later write never reaches.
    /// </summary>
    [TestMethod]
    public void DirtyPass_MatchesFullPass_ForEveryRectangle()
    {
        const int width = 10;
        var visual = new TextBlock { Text = "中文ab字" };
        var full = VisualSnapshotRenderer.Render(visual, width: width, maxHeight: 1);
        var baseStyle = visual.GetTheme().BaseTextStyle();

        for (var left = 0; left < width; left++)
        {
            for (var span = 1; left + span <= width; span++)
            {
                var dirty = new CellBuffer(width, 1);
                dirty.Clear(baseStyle);

                // The first render is the previous frame; the second one is the dirty pass over it.
                visual.RenderTree(dirty);

                var aligned = dirty.AlignToGlyphBoundaries(new Rectangle(left, 0, span, 1));
                dirty.PushClip(aligned);
                dirty.ClearCurrentClip(baseStyle);
                try
                {
                    visual.RenderTree(dirty);
                }
                finally
                {
                    dirty.PopClip();
                }

                AssertSameFrame(full, dirty, $"dirty pass over {new Rectangle(left, 0, span, 1)} (aligned to {aligned})");
            }
        }
    }

    /// <summary>
    /// Asserts two rendered frames hold the same cells.
    /// </summary>
    private static void AssertSameFrame(CellBuffer expected, CellBuffer actual, string because)
    {
        var expectedScalars = expected.UnsafeScalars;
        var actualScalars = actual.UnsafeScalars;
        var expectedCells = expected.UnsafeCells;
        var actualCells = actual.UnsafeCells;
        var expectedHyperlinks = expected.UnsafeHyperlinks;
        var actualHyperlinks = actual.UnsafeHyperlinks;

        for (var i = 0; i < expectedScalars.Length; i++)
        {
            var position = $"cell {i % expected.Width},{i / expected.Width}";
            Assert.AreEqual(expectedScalars[i], actualScalars[i], $"{because}: the glyph of {position} differs");
            Assert.AreEqual(expectedCells[i], actualCells[i], $"{because}: the style of {position} differs");
            Assert.AreEqual(expectedHyperlinks[i], actualHyperlinks[i], $"{because}: the hyperlink of {position} differs");
        }
    }

    /// <summary>
    /// End-to-end: hovering a control sitting right next to a wide glyph used to destroy the glyph.
    /// <para>
    /// The hover changes only the button style, so the frame goes through <c>SceneRenderMode.Dirty</c>.
    /// The dirty rect (button bounds expanded by one cell) starts on the continuation cell of the
    /// glyph, so <see cref="CellBuffer.ClearCurrentClip"/> cleared the lead one column to the left —
    /// outside the clip, therefore never repainted. The glyph came back as two blanks carrying the
    /// base background: a permanent black block on a dark theme, white on a light one.
    /// </para>
    /// <para>
    /// The observable signature is the emitted frame reaching back to the glyph column and writing
    /// blanks there. With the alignment the rect starts at the button, so nothing is written over
    /// the glyph and the frame is narrower.
    /// </para>
    /// </summary>
    [TestMethod]
    public void HoverNextToWideGlyph_DoesNotClobberGlyph()
    {
        var glyph = new TextBlock { Text = "中" };
        var button = new Button("x");
        var root = new HStack { Children = { glyph, button } }.Spacing(0);

        using var driver = new TerminalAppTestDriver(root, size: new TerminalSize(20, 3));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        var before = driver.Backend.GetOutText().Length;

        // Hover the button: style-only change, layout untouched.
        driver.Backend.PushEvent(new TerminalMouseEvent
        {
            Kind = TerminalMouseKind.Move,
            Button = TerminalMouseButton.None,
            X = button.Bounds.X + 1,
            Y = button.Bounds.Y,
        });
        driver.TickUntil(() => button.IsHovered);

        var delta = driver.Backend.GetOutText().Substring(before);

        // The glyph occupies the columns before the button; nothing may be written there.
        var glyphColumn = glyph.Bounds.X + 1; // 1-based ANSI column
        Assert.IsFalse(
            delta.Contains($"\u001b[1;{glyphColumn}H"),
            $"the frame reached back to column {glyphColumn} and overwrote the wide glyph with blanks. "
            + $"delta={delta}");

        // And the button column itself must still be written, i.e. the hover repaint did happen.
        var buttonColumn = button.Bounds.X + 1;
        StringAssert.Contains(delta, $"\u001b[1;{buttonColumn}H",
            $"the hovered control must still be repainted. delta={delta}");
    }
}
