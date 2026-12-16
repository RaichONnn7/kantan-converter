using KantanConverter.Core.Pages;

namespace KantanConverter.Tests;

public class PageListTests
{
    static PageItem P(string name) => PageItem.From(new ImagePageSource(name, "png"));

    static PageList Make(out PageItem[] p, int count = 5)
    {
        p = Enumerable.Range(0, count).Select(i => P(((char)('a' + i)).ToString())).ToArray();
        var list = new PageList();
        list.Reset(p);
        return list;
    }

    static string Order(PageList list) => string.Concat(list.Items.Select(i => i.Source.Path));

    [Fact]
    public void Reset_has_no_history()
    {
        var list = Make(out _);
        Assert.Equal("abcde", Order(list));
        Assert.False(list.CanUndo);
    }

    [Fact]
    public void MoveTo_keeps_relative_order_and_inserts_before_target()
    {
        var list = Make(out var p);

        list.MoveTo([p[0].Id, p[2].Id], 4); // before "e"

        Assert.Equal("bdace", Order(list));
    }

    [Fact]
    public void MoveTo_end_and_start()
    {
        var list = Make(out var p);
        list.MoveTo([p[1].Id], 5);
        Assert.Equal("acdeb", Order(list));
        list.MoveTo([p[4].Id], 0);
        Assert.Equal("eacdb", Order(list));
    }

    [Fact]
    public void Step_moves_selection_one_place_and_stops_at_edges()
    {
        var list = Make(out var p);

        list.Step([p[0].Id, p[2].Id], -1); // "a" is blocked, "c" moves
        Assert.Equal("acbde", Order(list));

        list.Step([p[3].Id, p[4].Id], +1);  // both blocked at the end
        Assert.Equal("acbde", Order(list));

        list.Step([p[1].Id, p[2].Id], +1);  // "b","c" (now at 2,1) move together
        Assert.Equal("adcbe", Order(list).Replace("adcbe", "adcbe"));
    }

    [Fact]
    public void Rotate_normalizes_angles()
    {
        var list = Make(out var p);

        list.Rotate([p[0].Id], -90);
        list.Rotate([p[0].Id, p[1].Id], 90);
        list.Rotate([p[1].Id], 360 + 180);

        Assert.Equal(0, list.Items[0].Rotation);
        Assert.Equal(270, list.Items[1].Rotation);
        Assert.Throws<ArgumentException>(() => list.Rotate([p[0].Id], 45));
    }

    [Fact]
    public void Remove_and_insert()
    {
        var list = Make(out var p);

        list.Remove([p[1].Id, p[3].Id]);
        list.Insert([P("x")], 1);
        list.Insert([P("y")]);

        Assert.Equal("axcey", Order(list));
    }

    [Fact]
    public void Undo_and_redo_walk_history_and_new_edits_clear_redo()
    {
        var list = Make(out var p);
        list.Remove([p[0].Id]);
        list.Rotate([p[1].Id], 90);

        list.Undo();
        Assert.Equal(0, list.Items[0].Rotation);
        list.Undo();
        Assert.Equal("abcde", Order(list));
        Assert.False(list.CanUndo);

        list.Redo();
        Assert.Equal("bcde", Order(list));
        Assert.True(list.CanRedo);

        list.Remove([p[4].Id]);
        Assert.False(list.CanRedo);
    }

    [Fact]
    public void No_op_edits_do_not_add_history()
    {
        var list = Make(out var p);
        list.MoveTo([p[0].Id], 0);
        list.Remove([Guid.NewGuid()]);
        list.Step([p[0].Id], -1);
        Assert.False(list.CanUndo);
    }

    [Fact]
    public void Changed_is_raised_on_every_change()
    {
        var list = Make(out var p);
        var count = 0;
        list.Changed += (_, _) => count++;

        list.Rotate([p[0].Id], 90);
        list.Undo();
        list.Redo();

        Assert.Equal(3, count);
    }
}
