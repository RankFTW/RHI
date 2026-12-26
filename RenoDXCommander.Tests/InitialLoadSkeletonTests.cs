using RenoDXCommander.Models;
using Xunit;

namespace RenoDXCommander.Tests;

public class InitialLoadSkeletonTests
{
    [Fact]
    public void InitialLoadComplete_OnSettings_RemovesSkeletonsAndDefersRebuild()
    {
        var result = MainWindow.ComputeInitialLoadUiTransition(
            loading: false,
            hasInitialized: false,
            currentPage: AppPage.Settings);

        Assert.True(result.RemoveSkeletons);
        Assert.False(result.ShowGameView);
        Assert.True(result.DeferLayoutRebuild);
    }

    [Fact]
    public void InitialLoadComplete_OnGameView_RemovesSkeletonsAndShowsGameView()
    {
        var result = MainWindow.ComputeInitialLoadUiTransition(
            loading: false,
            hasInitialized: false,
            currentPage: AppPage.GameView);

        Assert.True(result.RemoveSkeletons);
        Assert.True(result.ShowGameView);
        Assert.False(result.DeferLayoutRebuild);
    }

    [Theory]
    [InlineData(AppPage.About)]
    [InlineData(AppPage.Faq)]
    public void InitialLoadComplete_OnOtherPage_RemovesSkeletonsAndDefersRebuild(AppPage page)
    {
        var result = MainWindow.ComputeInitialLoadUiTransition(
            loading: false,
            hasInitialized: false,
            currentPage: page);

        Assert.True(result.RemoveSkeletons);
        Assert.False(result.ShowGameView);
        Assert.True(result.DeferLayoutRebuild);
    }

    [Theory]
    [InlineData(AppPage.GameView)]
    [InlineData(AppPage.Settings)]
    [InlineData(AppPage.About)]
    [InlineData(AppPage.Faq)]
    public void StillLoading_DoesNothing(AppPage page)
    {
        var result = MainWindow.ComputeInitialLoadUiTransition(
            loading: true,
            hasInitialized: false,
            currentPage: page);

        Assert.False(result.RemoveSkeletons);
        Assert.False(result.ShowGameView);
        Assert.False(result.DeferLayoutRebuild);
    }

    [Theory]
    [InlineData(AppPage.GameView)]
    [InlineData(AppPage.Settings)]
    [InlineData(AppPage.About)]
    [InlineData(AppPage.Faq)]
    public void SubsequentRefresh_DoesNothing(AppPage page)
    {
        var result = MainWindow.ComputeInitialLoadUiTransition(
            loading: false,
            hasInitialized: true,
            currentPage: page);

        Assert.False(result.RemoveSkeletons);
        Assert.False(result.ShowGameView);
        Assert.False(result.DeferLayoutRebuild);
    }
}
