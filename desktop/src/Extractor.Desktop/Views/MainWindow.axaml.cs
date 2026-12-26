using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Extractor.Desktop.ViewModels;

namespace Extractor.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private bool _isStopped;

    public MainWindow() => InitializeComponent();

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_isStopped || DataContext is not MainViewModel main) return;
        // Stays for the seconds the emulator takes to turn off, then closes for good.
        e.Cancel = true;
        if (main.IsClosing) return;
        try
        {
            await main.CloseAsync();
        }
        finally
        {
            _isStopped = true;
            Close();
        }
    }

    private void OnPhoneBack(object? sender, RoutedEventArgs e) => Phone.Screen?.Press("GoBack");

    private void OnPhoneHome(object? sender, RoutedEventArgs e) => Phone.Screen?.Press("GoHome");

    private async void OnPhonePaste(object? sender, RoutedEventArgs e) => await Phone.PasteAsync();
}
