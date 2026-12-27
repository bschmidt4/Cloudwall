using Cloudwall.Shared;
using Xunit;

namespace Cloudwall.Tests;

public class KeyHintTests
{
    [Theory]
    [InlineData("E: open the door", "<E>: open the door")]
    [InlineData("Burns for 3 min. E: add a branch\nX: take it apart", "Burns for 3 min. <E>: add a branch\n<X>: take it apart")]
    [InlineData("W and S: throttle, A and D: turn, Space and Ctrl: up and down", "<W> and <S>: throttle, <A> and <D>: turn, <Space> and <Ctrl>: up and down")]
    [InlineData("You could make: Plank. Press Tab", "You could make: Plank. Press <Tab>")]
    [InlineData("Press Tab and right-click your hat to put it on", "Press <Tab> and right-click your hat to put it on")]
    [InlineData("Hold T to talk, up to 20 m (Y)", "Hold <T> to talk, up to 20 m (<Y>)")]
    [InlineData("O: only while holding T", "<O>: only while holding <T>")]
    [InlineData("/ shows the keys   60 fps", "</> shows the keys   60 fps")]
    [InlineData("▲  W: lean forward", "▲  <W>: lean forward")]
    // None of these are keys.
    [InlineData("Hold the left button: be pulled in", "Hold the left button: be pulled in")]
    [InlineData("A stone axe is the first tool. I like it: it cuts", "A stone axe is the first tool. I like it: it cuts")]
    [InlineData("Left click: fell the tree", "Left click: fell the tree")]
    [InlineData("You have met Plan E. Hold On", "You have met Plan E. Hold On")]
    [InlineData("1/2: half", "1/2: half")]
    public void Hints_name_the_keys_that_were_chosen(string usual, string said) => Assert.Equal(said, KeyHints.Say(usual, k => $"<{k}>"));
}
