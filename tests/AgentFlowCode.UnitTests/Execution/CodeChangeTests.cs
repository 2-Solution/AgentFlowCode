namespace AgentFlowCode.UnitTests.Execution;

using AgentFlowCode.Application.Execution;
using Shouldly;
using Xunit;

/// <summary>Reading what "git diff" writes (issue #48).</summary>
public sealed class CodeChangeTests
{
    [Fact]
    public void Diff_BecomesFilesWithNumberedLines()
    {
        var change = CodeChange.Parse("agentflow/1", "abc", """
            diff --git a/src/my cart.cs b/src/my cart.cs
            index 1..2 100644
            --- a/src/my cart.cs
            +++ b/src/my cart.cs
            @@ -3,3 +3,3 @@ class Cart
             keep
            --- a list, not a file
            +++ x
             end
            diff --git a/old.txt b/old.txt
            deleted file mode 100644
            --- a/old.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -gone
            \ No newline at end of file
            diff --git a/logo.png b/logo.png
            new file mode 100644
            Binary files /dev/null and b/logo.png differ

            """.ReplaceLineEndings("\n"));

        change.Files.Select(f => (f.Path, f.State, f.AddedLines, f.RemovedLines, f.IsBinary)).ShouldBe(
        [
            ("src/my cart.cs", CodeFile.Changed, 1, 1, false), ("old.txt", CodeFile.Deleted, 0, 1, false), ("logo.png", CodeFile.Added, 0, 0, true),
        ]);
        change.Files[0].Lines.ShouldBe(
        [
            new('@', null, null, "class Cart"), new(' ', 3, 3, "keep"), new('-', 4, null, "-- a list, not a file"), new('+', null, 4, "++ x"), new(' ', 5, 5, "end"),
        ]);
        change.IsCut.ShouldBeFalse();
    }

    [Fact]
    public void AHugeFile_IsCut_ButCounted_AndLeavesRoomForTheOthers()
    {
        var change = CodeChange.Parse("b", "c", "diff --git a/big b/big\n@@ -0,0 +1,5000 @@\n" + string.Concat(Enumerable.Repeat("+x\n", 5000)) + "diff --git a/small b/small\n@@ -0,0 +1 @@\n+y\n");

        change.IsCut.ShouldBeTrue();
        change.Files[0].AddedLines.ShouldBe(5000);
        change.Files[0].Lines.Count.ShouldBe(CodeChange.MaxFileLines);
        change.Files[1].Lines.Last().Text.ShouldBe("y");
    }
}
