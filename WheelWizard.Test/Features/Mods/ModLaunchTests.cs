using WheelWizard.ApplicationData.Placement;
using WheelWizard.CustomDistributions;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.Mods;

public class ModLaunchTests
{
    [Theory]
    [InlineData(MyStuffMode.Off, true, false, true, true, true)]
    [InlineData(MyStuffMode.CtgpMusicOnly, true, false, true, true, true)]
    [InlineData(MyStuffMode.Off, true, false, false, true, false)] // the player plays without them
    [InlineData(MyStuffMode.FromPack, true, false, true, false, false)]
    [InlineData(MyStuffMode.Off, false, false, true, false, false)] // no mod is on
    [InlineData(MyStuffMode.Off, true, true, true, false, false)] // an open game would write its settings back
    [InlineData(null, true, false, true, false, false)] // before the first start
    public async Task GameSetting_IsTurnedOn_WhenThePlayerAgrees(
        MyStuffMode? mode,
        bool hasMods,
        bool isRunning,
        bool agrees,
        bool asks,
        bool turnsOn
    )
    {
        var fixture = new ModFixture();
        if (hasMods)
            fixture.AddMod("mod", "la_bike-fk.szs");
        var setting = Substitute.For<IMyStuffSetting>();
        setting.Read(Packs.Luminous).Returns(mode);
        setting.TurnOn(Packs.Luminous).Returns(Ok());
        var prompts = Substitute.For<IModPrompts>();
        prompts.AskToTurnOnAsync(default!, default).ReturnsForAnyArgs(agrees);
        var game = Substitute.For<ILauncherPlacement>();
        game.IsGameRunning.Returns(isRunning);

        Assert.True((await new ModLaunch(fixture.Placer, setting, prompts, game).PrepareAsync(Packs.Luminous)).IsSuccess);

        Assert.Equal(hasMods ? 1 : 0, fixture.InMyStuff.Length);
        await prompts.ReceivedWithAnyArgs(asks ? 1 : 0).AskToTurnOnAsync(default!, default);
        setting.Received(turnsOn ? 1 : 0).TurnOn(Packs.Luminous);
    }

    [Fact]
    public async Task ModsThatCannotBePlaced_StopTheStart()
    {
        var placer = Substitute.For<IModPlacer>();
        placer.Place(Packs.Luminous).Returns(Fail("The game is open"));
        var setting = Substitute.For<IMyStuffSetting>();

        var result = await new ModLaunch(placer, setting, Substitute.For<IModPrompts>(), Substitute.For<ILauncherPlacement>()).PrepareAsync(
            Packs.Luminous
        );

        Assert.Equal("The game is open", result.Error.Message);
        setting.DidNotReceiveWithAnyArgs().Read(default!);
    }
}
