namespace NQueen.GUI.Views;

public partial class InputPanel : UserControl
{
    public InputPanel()
    {
        InitializeComponent();

        // Ensure the delay slider respects the domain minimum (5 ms)
        Loaded += (_, __) =>
        {
            if (DelaySlider != null)
            {
                DelaySlider.Minimum = SimulationSettings.MinDelayInMilliseconds;
                DelaySlider.TickFrequency = 1;
                DelaySlider.IsSnapToTickEnabled = true;
            }
        };
    }

    private void BoardSizeInput_GotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.BeginBoardSizeEdit();
    }

    private void BoardSizeInput_LostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.EndBoardSizeEdit();
    }
}
