using NQueen.GUI.Infrastructure;
using NQueen.GUI.Views;
using System.Windows.Input;

namespace NQueen.ViewModelTests.Tests.Gui;

[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class ViewSmokeTests
{
    private static bool Hosted<T>(FrameworkElement owner, string name) =>
        owner.FindName(name) is ContentControl { Content: T };

    [Fact]
    public void WhenStartupHandlerFailsThenOriginalExceptionIsPreserved() =>
        WpfTestHost.Run(() =>
        {
            var app = Application.Current;
            var failure = new InvalidOperationException("Startup handler failed.");
            void Handler(object sender, StartupEventArgs args) => throw failure;
            app.Startup += Handler;
            try
            {
                var startup = typeof(NQueen.GUI.App).GetMethod("OnStartup", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var args = (StartupEventArgs)Activator.CreateInstance(typeof(StartupEventArgs), nonPublic: true)!;

                var error = Should.Throw<TargetInvocationException>(() => startup.Invoke(app, [args]));
                error.InnerException.ShouldBeSameAs(failure);
            }
            finally
            {
                app.Startup -= Handler;
            }
        });

    [Theory]
    [InlineData(typeof(ChessboardView))]
    [InlineData(typeof(InputPanel))]
    [InlineData(typeof(SimulationPanel))]
    [InlineData(typeof(SelectedSolutionBar))]
    [InlineData(typeof(SolutionListPanel))]
    [InlineData(typeof(SolutionSummaryPanel))]
    public void WhenViewConstructedThenComponentInitializes(Type viewType)
    {
        var created = WpfTestHost.Run(() => Activator.CreateInstance(viewType) is UserControl);

        created.ShouldBeTrue();
    }

    [Fact]
    public void WhenInputPanelLoadedThenDelaySliderUsesDomainMinimum()
    {
        var minimum = WpfTestHost.Run(() =>
        {
            var panel = new InputPanel();
            panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            return ((Slider)panel.FindName("DelaySlider")).Minimum;
        });

        minimum.ShouldBe(SimulationSettings.MinDelayInMilliseconds);
    }

    [Fact]
    public void WhenBoardSizeIsEditedGpuEligibilityUpdatesWithoutLosingFocus() =>
        WpfTestHost.Run(() =>
        {
            using var vm = TestHelpers.CreateMainViewModel(21, SolutionMode.All, DisplayMode.Hide);
            var panel = new InputPanel { DataContext = vm };
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            var input = (TextBox)panel.FindName("BoardSizeInput");
            var gpu = (CheckBox)panel.FindName("GpuCheckBox");

            gpu.IsEnabled.ShouldBeFalse();
            input.Text = "20";
            vm.BoardSizeText.ShouldBe("20");
            gpu.IsEnabled.ShouldBeTrue();
            gpu.IsChecked = true;
            vm.UseGpuCountOnly.ShouldBeTrue();

            input.Text = "21";
            gpu.IsEnabled.ShouldBeFalse();
            vm.UseGpuCountOnly.ShouldBeFalse();
        });

    [Theory]
    [InlineData(SolutionMode.All)]
    [InlineData(SolutionMode.Unique)]
    public void WhenBoardSizeIsRetypedGpuSelectionIsPreservedOnlyForSupportedSize(SolutionMode mode) =>
        WpfTestHost.Run(() =>
        {
            using var vm = TestHelpers.CreateMainViewModel(19, mode, DisplayMode.Hide);
            var panel = new InputPanel { DataContext = vm };
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            var input = (TextBox)panel.FindName("BoardSizeInput");
            var gpu = (CheckBox)panel.FindName("GpuCheckBox");
            gpu.IsChecked = true;
            vm.UseGpuCountOnly.ShouldBeTrue();

            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, null)
                { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            input.Text = "";
            vm.UseGpuCountOnly.ShouldBeFalse();
            input.Text = "2";
            vm.UseGpuCountOnly.ShouldBeFalse();
            input.Text = "20";
            gpu.IsEnabled.ShouldBeTrue();
            gpu.IsChecked.ShouldBe(true);
            vm.UseGpuCountOnly.ShouldBeTrue();

            input.Text = "21";
            gpu.IsEnabled.ShouldBeFalse();
            vm.UseGpuCountOnly.ShouldBeFalse();
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            input.Text = "20";
            gpu.IsEnabled.ShouldBeTrue();
            vm.UseGpuCountOnly.ShouldBeFalse();
        });

    [Fact]
    public void WhenBoardSizeIsRetypedGpuIsNotSelectedWithoutOptInOrAfterModeChange() =>
        WpfTestHost.Run(() =>
        {
            using var vm = TestHelpers.CreateMainViewModel(19, SolutionMode.All, DisplayMode.Hide);
            var panel = new InputPanel { DataContext = vm };
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            var input = (TextBox)panel.FindName("BoardSizeInput");
            var gpu = (CheckBox)panel.FindName("GpuCheckBox");

            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, null)
                { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            input.Text = "2";
            input.Text = "20";
            vm.UseGpuCountOnly.ShouldBeFalse();
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

            gpu.IsChecked = true;
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, null)
                { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            input.Text = "2";
            vm.SolutionMode = SolutionMode.Single;
            vm.SolutionMode = SolutionMode.Unique;
            input.Text = "20";
            vm.CanSelectGpuCountOnly.ShouldBeTrue();
            vm.UseGpuCountOnly.ShouldBeFalse();
        });

    [Fact]
    public void WhenMainWindowConstructedThenPlaceholdersHostChildViews()
    {
        var hosted = WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            using var window = provider.GetRequiredService<MainWindow>();
            return Hosted<ChessboardView>(window, "chessboardPlaceholder")
                && Hosted<InputPanel>(window, "inputPanelPlaceHolder")
                && Hosted<SimulationPanel>(window, "simulationPanelPlaceHolder");
        });

        hosted.ShouldBeTrue();
    }

    [Fact]
    public void WhenMainWindowConstructedThenTitleShowsCurrentFrameworkAndLanguage()
    {
        var title = WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            using var window = provider.GetRequiredService<MainWindow>();
            return window.Title;
        });

        title.ShouldContain(".NET 11 / C# 15");
    }

    [Fact]
    public void WhenMainWindowLoadedThenBoardUsesDesignSize()
    {
        var width = WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            using var window = provider.GetRequiredService<MainWindow>();
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            return window.MainViewModel.ChessboardVm.WindowWidth;
        });

        width.ShouldBe(640);
    }

    [Fact]
    public void WhenMainWindowLoadedWithoutChessboardThenThrows() =>
        WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            using var window = provider.GetRequiredService<MainWindow>();
            ((ContentControl)window.FindName("chessboardPlaceholder")).Content = null;

            var error = Should.Throw<InvalidOperationException>(
                () => window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)));
            error.Message.ShouldBe("chessboardPlaceholder.Content is not a ChessboardView.");
        });

    [Fact]
    public void WhenMainWindowClosedThenViewModelIsReleased() =>
        WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            var window = provider.GetRequiredService<MainWindow>();

            window.Close();

            window.MainViewModel.ShouldBeNull();
            window.Dispose();
        });

    [Fact]
    public void WhenMainWindowCloseIsCancelledThenViewModelRemainsAvailable() =>
        WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            var window = provider.GetRequiredService<MainWindow>();
            static void CancelClose(object? sender, System.ComponentModel.CancelEventArgs args) => args.Cancel = true;
            window.Closing += CancelClose;

            window.Close();

            window.MainViewModel.ShouldNotBeNull();
            window.Closing -= CancelClose;
            window.Close();
            window.MainViewModel.ShouldBeNull();
        });

    [Fact]
    public void WhenMainWindowDisposedTwiceThenViewModelIsReleased()
    {
        var released = WpfTestHost.Run(() =>
        {
            using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
            var window = provider.GetRequiredService<MainWindow>();
            window.Dispose();
            window.Dispose();
            return window.MainViewModel is null;
        });

        released.ShouldBeTrue();
    }

    [Fact]
    public void WhenMainWindowHasNullViewModelThenThrows() => WpfTestHost.Run(() =>
                                                                   {
                                                                       using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
                                                                       Should.Throw<ArgumentNullException>(() => new MainWindow(null!, provider));
                                                                   });

    [Fact]
    public void WhenMainWindowHasNullServiceProviderThenThrows() => WpfTestHost.Run(() =>
                                                                         {
                                                                             using var provider = (ServiceProvider)GuiServiceCollectionExtensions.BuildGuiServiceProvider();
                                                                             var viewModel = provider.GetRequiredService<MainViewModel>();
                                                                             Should.Throw<ArgumentNullException>(() => new MainWindow(viewModel, null!));
                                                                         });
}
