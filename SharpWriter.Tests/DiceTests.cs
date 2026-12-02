using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Dice (Phase 32): reading rolls as 5e and DCC write them, rolling them, the dice chain, and rolls in the text.</summary>
[Collection("Dice")]   // Dice.Throw is shared: these tests set it in turn
public class DiceTests : IDisposable
{
    private readonly Func<int, int> _throw = Dice.Throw;

    public void Dispose() => Dice.Throw = _throw;

    /// <summary>Dice that come up as given, in order.</summary>
    static void Loaded(params int[] values)
    {
        var queue = new Queue<int>(values);
        Dice.Throw = sides => queue.Count > 0 ? queue.Dequeue() : 1;
    }

    [Theory]
    [InlineData("2d6+1", "2d6+1")]
    [InlineData("d20", "d20")]
    [InlineData(" 1d8 + 2 ", "d8+2")]
    [InlineData("d%", "d%")]
    [InlineData("1d100", "d%")]
    [InlineData("4d6dl1", "4d6kh3")]
    [InlineData("4d6k3", "4d6kh3")]
    [InlineData("2d20kl1", "2d20kl1")]
    [InlineData("adv", "2d20kh1")]
    [InlineData("disadvantage", "2d20kl1")]
    [InlineData("adv+5", "2d20kh1+5")]
    [InlineData("3d6−2", "3d6-2")]
    [InlineData("d30+d24", "d30+d24")]
    [InlineData("-1+d4", "-1+d4")]
    public void Rolls_are_read_as_written(string written, string expected) => Assert.Equal(expected, Dice.Write(Dice.Parse(written).Terms!));

    [Theory]
    [InlineData("")]
    [InlineData("2d")]
    [InlineData("d0")]
    [InlineData("5")]
    [InlineData("2d6 3")]
    [InlineData("1001d6")]
    [InlineData("4d6kh5")]
    [InlineData("fireball")]
    public void Not_rolls_say_why(string written)
    {
        var (terms, error) = Dice.Parse(written);
        Assert.Null(terms);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void A_roll_adds_its_dice_and_modifiers()
    {
        Loaded(4, 3);
        var (result, _) = Dice.Roll("2d6+1");
        Assert.Equal(8, result!.Total);
        Assert.Equal("[4, 3] + 1", result.Breakdown);
        Assert.Equal("2d6+1 = 8: [4, 3] + 1", result.Described);
        Assert.Equal("8 (2d6+1)", result.ForText);
    }

    [Fact]
    public void Dropping_and_keeping_count_the_right_dice()
    {
        Loaded(6, 1, 5, 3);
        var (ability, _) = Dice.Roll("4d6dl1");
        Assert.Equal(14, ability!.Total);
        Assert.Equal("[6, (1), 5, 3]", ability.Breakdown);
        Assert.Equal("4d6dl1", ability.Expression);   // said as written

        Loaded(7, 15);
        Assert.Equal(15, Dice.Roll("adv").Result!.Total);
        Loaded(7, 15);
        Assert.Equal(5, Dice.Roll("dis-2").Result!.Total);

        Loaded(9, 9);   // equal dice: the first counts
        Assert.Equal("[9, (9)]", Dice.Roll("2d20kh1").Result!.Breakdown);
    }

    [Fact]
    public void A_natural_20_or_1_on_a_lone_d20_is_noted()
    {
        Loaded(20);
        Assert.Equal("A natural 20!", Dice.Roll("d20+5").Result!.Natural);
        Loaded(1, 12);
        Assert.Equal("A natural 1.", Dice.Roll("dis").Result!.Natural);
        Loaded(20, 20);
        Assert.Null(Dice.Roll("2d20").Result!.Natural);   // two that count: no one natural
        Loaded(6);
        Assert.Null(Dice.Roll("d6").Result!.Natural);
    }

    [Fact]
    public void Every_die_DCC_and_5e_use_rolls_within_its_sides()
    {
        Dice.Throw = _throw;
        foreach (var sides in Dice.Offered)
            for (var i = 0; i < 200; i++)
            {
                var total = Dice.Roll($"d{sides}").Result!.Total;
                Assert.InRange(total, 1, sides);
            }
    }

    [Theory]
    [InlineData("d20", 1, "d24")]
    [InlineData("d20", -1, "d16")]
    [InlineData("2d6+1", 1, "2d7+1")]
    [InlineData("d3", -1, "d3")]
    [InlineData("d30", 1, "d30")]
    [InlineData("d100", 1, "d%")]
    [InlineData("d14+d4", 2, "d20+d6")]
    public void The_dice_chain_steps_each_die(string expression, int steps, string expected) => Assert.Equal(expected, Dice.Step(expression, steps));

    [Fact]
    public void A_roll_says_its_range() => Assert.Equal((3, 13), Dice.Range(Dice.Parse("2d6+1").Terms!));

    [Theory]
    [InlineData("Hit Points 7 (2d6)", 14, "2d6")]
    [InlineData("Hit: 5 (1d8 + 2) slashing", 11, "1d8+2")]
    [InlineData("roll a d20 now", 7, "d20")]
    [InlineData("roll a d20 now", 10, "d20")]   // just after it
    [InlineData("4d6dl1 for each", 0, "4d6dl1")]
    [InlineData("d% on the table", 1, "d%")]
    [InlineData("DCC's d7 fumble", 7, "d7")]
    public void A_roll_written_in_the_text_is_found(string text, int index, string expected) =>
        Assert.Equal(expected, Dice.ExpressionAt(text, index)?.Expression);

    [Theory]
    [InlineData("the d6x rule", 5)]
    [InlineData("Ad2 nothing", 1)]
    [InlineData("roll a d20 now", 3)]
    [InlineData("and d0", 5)]
    public void Words_that_are_not_rolls_are_left_alone(string text, int index) => Assert.Null(Dice.ExpressionAt(text, index));
}
