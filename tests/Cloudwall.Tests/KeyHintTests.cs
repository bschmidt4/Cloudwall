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

    [Theory]
    [InlineData("E: pick up 2 stone", "")]
    [InlineData("Left click: fell the tree", "")]
    [InlineData("E: feed berries to the horse\nX: get off the horse", "")]
    [InlineData("Z: land   Shift: faster   Space and Ctrl: up and down", "")]
    [InlineData("Hold the left button: be pulled in. Ctrl: climb down. Space: jump off", "")]
    [InlineData("You watch Ann unseen. E: stop", "You watch Ann unseen.")]
    [InlineData("Burns for 3 min. E: add a branch\nX: take it apart", "Burns for 3 min.")]
    [InlineData("The fire burns for 3 more minutes. E: add a branch", "")]
    [InlineData("Wheat, ripe in 5 min. X: pull it up", "")]
    [InlineData("\"Sloop\": 3 of 40 pieces. It still takes 2 more planks", "It still takes 2 more planks")]
    [InlineData("Your bed. You wake up here if you die", "")]
    [InlineData("In the pot: trout, berries. There is no water in it\nE: throw in mushroom", "In the pot: trout, berries. There is no water in it")]
    [InlineData("Something bites! Click to pull it out", "Something bites!")]
    [InlineData("You are thirsty. Press E beside a river or lake to drink", "You are thirsty.")]
    [InlineData("E: buy Iron sword for 12 coins\nRelic. Does 48", "Iron sword, 12 coins\nRelic. Does 48")]
    [InlineData("E: sell 3 wood for 1 coin\nX: take it back", "3 wood, 1 coin")]
    [InlineData("Click: repair it with 2 planks (30% worn)   X: take down the wall", "")]
    [InlineData("Hold the click: fly where you look (80%)", "80%")]
    [InlineData("E: put the log in the cart (3 of 6)", "")]
    [InlineData("Click: set the keg here and light it. It goes off after 4 seconds", "It goes off after 4 seconds")]
    [InlineData("Look at where the wall should go. It needs something to hold it up", "It needs something to hold it up")]
    [InlineData("“Take 3 wood to the mill. 5 coins for it”\nE: stick an arrow through it and take it on", "“Take 3 wood to the mill. 5 coins for it”")]
    [InlineData("You need a pick in hand to mine this stone", "")]
    [InlineData("Locked. Beat those who guard it first", "Locked. Beat those who guard it first")]
    public void Hints_on_screen_tell_facts_and_no_keys(string hint, string shown) => Assert.Equal(shown, KeyHints.Facts(hint));

    [Fact]
    public void The_missing_tool_is_named_to_whoever_tries() =>
        Assert.Equal("You need an axe in hand to fell this tree", KeyHints.Facts("You need an axe in hand to fell this tree", tries: true));
}
