// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Terminal.UI.Tests;

/// <summary>
/// Tests for <see cref="TerminalApp.RequestRegionRender"/>, the targeted counterpart to
/// <see cref="TerminalApp.RequestFullRender"/>. The motivating scenario is a terminal that
/// overwrites cells behind the renderer's back (for example an IME composition overlay that
/// restores cells without their colors): the application buffer is correct, so a diff-only
/// render emits nothing, and only rewriting the damaged region can repair it.
/// </summary>
[TestClass]
public sealed class TerminalAppRegionRenderTests
{
    [TestMethod]
    public void RequestRegionRender_RewritesOnlyTheRegion()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(20, 5));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        var backend = driver.Backend;
        var before = backend.GetOutText().Length;

        // Nothing changed: settle the loop so a plain diff emits nothing.
        driver.Tick(5);
        var settled = backend.GetOutText().Length;
        Assert.AreEqual(before, settled, "an unchanged frame should not emit anything");

        // Damage a region outside of any content (the right half of the screen).
        driver.App.RequestRegionRender(new Rectangle(10, 0, 10, 5));
        driver.Tick(5);

        var delta = backend.GetOutText().Substring(settled);

        // The region is rewritten, and the left half is untouched.
        StringAssert.Contains(delta, "\x1b[1;11H");
        Assert.IsFalse(delta.Contains("\x1b[1;1H"), $"cells outside the region must not be rewritten: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_DoesNotEraseTheWholeScreen()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(20, 5));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        driver.App.RequestRegionRender(new Rectangle(0, 0, 4, 1));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);

        // A full repaint starts with a clear-screen (ED 2); a region render must not.
        Assert.IsFalse(delta.Contains("\x1b[2J"), $"a region render must not clear the screen: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_IsIgnored_ForEmptyRegion()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(20, 5));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        driver.App.RequestRegionRender(new Rectangle(5, 5, 0, 0));
        driver.Tick(5);

        Assert.AreEqual(settled, driver.Backend.GetOutText().Length, "an empty region must be a no-op");
    }

    [TestMethod]
    public void RequestRegionRender_IsConsumedByTheRenderThatAppliesIt()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(20, 5));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        driver.App.RequestRegionRender(new Rectangle(10, 0, 10, 5));
        driver.Tick(5);
        var afterRepair = driver.Backend.GetOutText().Length;
        Assert.IsTrue(afterRepair > settled, "the invalidated region should have been rewritten");

        // The next frame must be silent again: the region was consumed.
        driver.Tick(5);
        Assert.AreEqual(afterRepair, driver.Backend.GetOutText().Length, "an invalidated region must not repeat every frame");
    }

    [TestMethod]
    public void RequestRegionRender_ForcesEveryRow_WhenRegionIsTallerThanWide()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(10, 10));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        // (1,1,3,6): right edge 4, bottom edge 7 — only the bottom edge covers every row.
        driver.App.RequestRegionRender(new Rectangle(1, 1, 3, 6));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);
        for (var y = 1; y <= 6; y++)
        {
            StringAssert.Contains(delta, $"\x1b[{y + 1};2H", $"row {y + 1} of the region must be rewritten: {delta}");
        }

        Assert.IsFalse(delta.Contains("\x1b[1;"), $"rows above the region must not be rewritten: {delta}");
        Assert.IsFalse(delta.Contains("\x1b[8;"), $"rows below the region must not be rewritten: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_DoesNotRewriteRowsBelowTheRegion()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(10, 10));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        // (2,2,5,2): right edge 7, bottom edge 4 — rows 4..6 are outside the region.
        driver.App.RequestRegionRender(new Rectangle(2, 2, 5, 2));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);
        StringAssert.Contains(delta, "\x1b[3;3H");
        StringAssert.Contains(delta, "\x1b[4;3H");
        Assert.IsFalse(delta.Contains("\x1b[5;"), $"rows below the region must not be rewritten: {delta}");
        Assert.IsFalse(delta.Contains("\x1b[6;"), $"rows below the region must not be rewritten: {delta}");
        Assert.IsFalse(delta.Contains("\x1b[7;"), $"rows below the region must not be rewritten: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_ExpandsLeft_ToIncludeWideGlyphLead()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "中" }, size: new TerminalSize(6, 1));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        // The wide glyph occupies columns 0 and 1. Invalidate starting at its continuation cell.
        driver.App.RequestRegionRender(new Rectangle(1, 0, 2, 1));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);

        // The run must start at column 1 (1-based), i.e. the lead cell of the wide glyph.
        StringAssert.Contains(delta, "\x1b[1;1H");
        Assert.IsFalse(delta.Contains("\x1b[1;2H"), $"the run must not start on the continuation cell: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_RepairsEachRegionWithoutRewritingTheGap()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(8, 2));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        driver.App.RequestRegionRender(new Rectangle(2, 0, 1, 1));
        driver.App.RequestRegionRender(new Rectangle(5, 1, 1, 1));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);

        // Each requested cell is written at its own position; the cells between the requests stay untouched.
        StringAssert.Contains(delta, "\x1b[1;3H");
        StringAssert.Contains(delta, "\x1b[2;6H");
        Assert.IsFalse(delta.Contains("\x1b[1;4H"), $"cells between the regions must not be rewritten: {delta}");
        Assert.IsFalse(delta.Contains("\x1b[2;3H"), $"cells outside the second region must not be rewritten: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_ClipsAnAreaLargerThanTheViewport()
    {
        using var driver = new TerminalAppTestDriver(new TextBlock { Text = "hello" }, size: new TerminalSize(8, 2));
        driver.TickUntil(() => driver.App.Root.Bounds.Width > 0);

        driver.Tick(5);
        var settled = driver.Backend.GetOutText().Length;

        driver.App.RequestRegionRender(new Rectangle(1, -5, int.MaxValue, int.MaxValue));
        driver.Tick(5);

        var delta = driver.Backend.GetOutText().Substring(settled);
        StringAssert.Contains(delta, "\x1b[1;2H");
        Assert.IsFalse(delta.Contains("\x1b[1;1H"), $"the clipped area starts at column 2: {delta}");
    }

    [TestMethod]
    public void RequestRegionRender_CalledDuringRender_AppliesToNextFrame()
    {
        var visual = new RequestOnRenderVisual { Region = new Rectangle(0, 0, 2, 1) };
        using var driver = new TerminalAppTestDriver(visual, size: new TerminalSize(20, 5));

        // The first frame is rendered normally; the repair is deferred until the next frame.
        driver.TickUntil(() => visual.Requested, maxTicks: 5);
        var afterFirst = driver.Backend.GetOutText().Length;
        Assert.IsTrue(visual.Requested);

        driver.Tick(5);
        var delta = driver.Backend.GetOutText().Substring(afterFirst);
        StringAssert.Contains(delta, "\x1b[1;1H");
        Assert.DoesNotContain("\x1b[2J", delta);
    }

    private sealed class RequestOnRenderVisual : Visual
    {
        public Rectangle Region { get; init; }

        public bool Requested { get; private set; }

        protected override SizeHints MeasureCore(in LayoutConstraints constraints)
            => SizeHints.Fixed(new Size(5, 1));

        protected override void RenderOverride(CellBuffer buffer)
        {
            buffer.WriteText(Bounds.X, Bounds.Y, "hello", Style.None);
            if (!Requested && App is { } app)
            {
                Requested = true;
                app.RequestRegionRender(Region);
            }
        }
    }
}