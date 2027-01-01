using System.Text.Json.Nodes;
using Yaeger.Diagnostics;

namespace Yaeger.Tests.Diagnostics;

public class DrawCallLogTests
{
    private static JsonNode Read(DrawCallLog log, bool isCrash = false) =>
        JsonNode.Parse(log.Serialize(isCrash))!;

    [Fact]
    public void Serialize_ShouldListDrawCallsInOrder()
    {
        var log = new DrawCallLog();
        log.Add(new DrawCall("Renderer", 412, Texture: "tiles.png"));
        log.Add(new DrawCall("Renderer3D", 1200, 12, "brick.png", 3));
        log.Add(new DrawCall("GizmoRenderer", 9, IsLines: true));

        var calls = Read(log)["drawCalls"]!.AsArray();

        Assert.Equal(
            [
                """{"renderer":"Renderer","texture":"tiles.png","triangles":412}""",
                """{"renderer":"Renderer3D","mesh":3,"texture":"brick.png","triangles":1200,"instances":12}""",
                """{"renderer":"GizmoRenderer","lines":9}""",
            ],
            calls.Select(call => call!.ToJsonString())
        );
    }

    [Fact]
    public void Serialize_ShouldOnlyListCurrentFrame()
    {
        var log = new DrawCallLog();
        log.Add(new DrawCall("First", 1));
        log.EndFrame();
        log.Add(new DrawCall("Second", 1));
        log.EndFrame();
        log.Add(new DrawCall("Third", 1));

        var dump = Read(log);

        Assert.Equal(3, dump["frame"]!.GetValue<int>());
        var call = Assert.Single(dump["drawCalls"]!.AsArray());
        Assert.Equal("Third", call!["renderer"]!.GetValue<string>());
    }

    [Fact]
    public void Serialize_ShouldFallBackToPreviousFrame_WhenCrashedBeforeDrawing()
    {
        var log = new DrawCallLog();
        log.Add(new DrawCall("Renderer", 1));
        log.EndFrame();

        Assert.Equal(1, Read(log, isCrash: true)["frame"]!.GetValue<int>());
        Assert.Equal(2, Read(log, isCrash: false)["frame"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_ShouldListPartOfFrame_WhenCrashedWhileDrawing()
    {
        var log = new DrawCallLog();
        log.Add(new DrawCall("Complete", 1));
        log.EndFrame();
        log.Add(new DrawCall("Partial", 1));

        var call = Assert.Single(Read(log, isCrash: true)["drawCalls"]!.AsArray());

        Assert.Equal("Partial", call!["renderer"]!.GetValue<string>());
    }

    [Fact]
    public void Add_ShouldOnlyCountDrawCallsBeyondLimit()
    {
        var log = new DrawCallLog();
        for (var i = 0; i < DrawCallLog.MaxDrawCalls + 5; i++)
            log.Add(new DrawCall("Renderer", 1));

        var dump = Read(log);

        Assert.Equal(DrawCallLog.MaxDrawCalls + 5, dump["count"]!.GetValue<int>());
        Assert.Equal(DrawCallLog.MaxDrawCalls, dump["drawCalls"]!.AsArray().Count);
    }

    [Fact]
    public void Summarize_ShouldGiveTotalAndEachRenderersShare()
    {
        var log = new DrawCallLog();
        log.Add(new DrawCall("GizmoRenderer", 9, IsLines: true));
        log.Add(new DrawCall("Renderer3D", 100, 3));
        log.Add(new DrawCall("Renderer3D", 50));

        Assert.Equal(
            ["3 in frame 1", "2 by Renderer3D: 350 triangles", "1 by GizmoRenderer: 9 lines"],
            log.Summarize(isCrash: false)
        );
    }

    [Fact]
    public void Summarize_ShouldSayWhenNothingWasDrawn()
    {
        Assert.Equal(
            "nothing was drawn in frame 1",
            Assert.Single(new DrawCallLog().Summarize(isCrash: false))
        );
    }
}
