using FullQueue.Core;
using Xunit;

namespace FullQueue.Tests;

public class OrderTextTests
{
    private static readonly ActionText Craft = new("craft_icon", "Craft");

    [Fact]
    public void An_order_from_no_button_shows_its_action_icon_and_name()
    {
        Assert.Equal(Craft, OrderText.Of(Craft, buttonIcon: null, keyedName: null));
    }

    [Fact]
    public void An_order_from_a_furniture_button_shows_that_button_icon_like_the_game_first_five()
    {
        Assert.Equal(new ActionText("refuel_icon", "Craft"), OrderText.Of(Craft, "refuel_icon", keyedName: null));
    }

    [Fact]
    public void A_button_with_no_icon_leaves_the_action_icon()
    {
        Assert.Equal(Craft, OrderText.Of(Craft, buttonIcon: "", keyedName: null));
    }

    [Fact]
    public void An_order_with_a_name_key_shows_that_name_and_keeps_the_icon_rule()
    {
        Assert.Equal(new ActionText("craft_icon", "Water the pot"), OrderText.Of(Craft, buttonIcon: null, keyedName: "Water the pot"));
        Assert.Equal(new ActionText("pot_icon", "Water the pot"), OrderText.Of(Craft, "pot_icon", "Water the pot"));
    }
}
