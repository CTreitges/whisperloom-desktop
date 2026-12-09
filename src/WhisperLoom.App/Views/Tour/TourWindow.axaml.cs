using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace WhisperLoom.App.Views.Tour;

/// <summary>
/// Fenster der Einstiegs-Tour: Tasten (→ weiter, ← zurück, Esc schließt; Enter löst den fokussierten Hauptknopf aus) und der
/// Fokus auf der Hauptaktion des Schritts. Schließen löst die Abos des Modells.
/// </summary>
public partial class TourWindow : Window
{
    public TourWindow() => InitializeComponent();

    public TourWindow(TourViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.CloseRequested += Close;
        viewModel.PropertyChanged += OnViewModelChanged;
        Design.SystemTheme.Follow(this, Application.Current?.PlatformSettings);
        // Doku: docs.avaloniaui.net/docs/concepts/input/routed-events (Tunnel vor der Liste, abgerufen 2026-12-09).
        AddHandler(KeyDownEvent, OnTourKey, RoutingStrategies.Tunnel);
        Opened += (_, _) => FocusMain();
        Closed += (_, _) =>
        {
            viewModel.CloseRequested -= Close;
            viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel.Dispose();
        };
    }

    public TourViewModel? Tour => DataContext as TourViewModel;

    private void OnTourKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || Tour is not { } tour)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Escape:
                tour.Close();
                break;
            case Key.Right when tour.ShowSteps:
                tour.Next();
                break;
            case Key.Left when tour.ShowSteps:
                tour.Back();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Schritt- oder Ansichtswechsel: Der Hauptknopf kann verschwunden sein (letzter Schritt, Angebot angenommen).</summary>
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TourViewModel.Index) or nameof(TourViewModel.IsOffer))
        {
            Dispatcher.UIThread.Post(() =>
            {
                StepContent.Offset = default;
                if (FocusManager?.GetFocusedElement() is not InputElement { IsEffectivelyVisible: true })
                {
                    FocusMain();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void FocusMain()
    {
        var main = Tour switch
        {
            { IsOffer: true } => OfferStartButton,
            { IsLast: true } => FinishButton,
            _ => NextButton,
        };
        main.Focus(NavigationMethod.Tab);
    }
}
