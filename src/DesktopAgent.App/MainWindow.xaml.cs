using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopAgent.App.Services;
using DesktopAgent.Automation;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.App;

public partial class MainWindow : Window, IConfirmationPrompt
{
    private CompositionRoot? _root;
    private readonly DispatcherTimer _timer;
    private readonly HotkeyHook _stopHotkey = new();
    private readonly HotkeyHook _toggleHotkey = new();
    private readonly OverlayWindow _overlay = new();
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _listenCts;
    private DateTime _lastEscapeUtc = DateTime.MinValue;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => RefreshResources();
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PromptBox.TextChanged += (_, _) => PlaceholderText.Visibility = string.IsNullOrEmpty(PromptBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    public Task<bool> ConfirmAsync(ConfirmationRequest request, CancellationToken cancellationToken)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            _overlay.ShowReview(request.Message);
            SetStatus("Review pending");
            var dialog = new ReviewWindow(request.Message) { Owner = this };
            var allowed = dialog.ShowDialog() == true;
            _overlay.ShowReview(string.Empty);
            return allowed;
        }).Task;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        PlaceTopCenter();
        _overlay.Show();

        try
        {
            _root = await CompositionRoot.CreateAsync(this, _overlay);
            _root.Orchestrator.Activity += (_, evt) => Dispatcher.Invoke(() => SetStatus(evt.Message));
            _root.Orchestrator.StateChanged += (_, state) => Dispatcher.Invoke(() =>
            {
                if (state is TaskRunState.Completed or TaskRunState.Failed or TaskRunState.Cancelled or TaskRunState.Idle)
                {
                    StopButton.Visibility = Visibility.Collapsed;
                }
            });
            _root.EmergencyStop.StopRequested += async (_, _) =>
            {
                await _root.Desktop.ReleaseHeldInputsAsync();
                Dispatcher.Invoke(() =>
                {
                    StopButton.Visibility = Visibility.Collapsed;
                    SetStatus("Stopped");
                });
                if (_root is not null)
                {
                    await _root.Pointer.HideAsync();
                }
            };
            _root.Desktop.AutomatedInput += (_, _) => _root.Takeover.NotifyAutomatedInput();
            _root.Takeover.UserTookOver += (_, _) => Dispatcher.Invoke(HandleTakeover);
            _root.Takeover.EscapeTwice += (_, _) => Dispatcher.Invoke(() =>
            {
                _runCts?.Cancel();
                _root.EmergencyStop.RequestStop("Escape twice");
            });

            var helper = new WindowInteropHelper(this);
            helper.EnsureHandle();
            _stopHotkey.Pressed += (_, _) => _root.EmergencyStop.RequestStop("Global hotkey");
            _stopHotkey.Attach(helper.Handle, _root.Permissions.Settings.EmergencyHotkey, HotkeyHook.HotkeyId);
            _toggleHotkey.Pressed += (_, _) => ToggleBar();
            try
            {
                _toggleHotkey.Attach(helper.Handle, "Ctrl+Space", HotkeyHook.HotkeyId + 1);
            }
            catch (InvalidOperationException)
            {
                // Another app may already own Ctrl+Space. The bar remains usable.
            }

            _timer.Start();
            RefreshResources();
            PromptBox.Focus();
            SetStatus(_root.Llm.Status.ModelPresent ? "Ready" : "Model missing");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Startup failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void MainWindow_Closed(object? sender, EventArgs e)
    {
        _timer.Stop();
        _listenCts?.Cancel();
        _stopHotkey.Dispose();
        _toggleHotkey.Dispose();
        _root?.Takeover.Dispose();
        _root?.Observer.Stop();
        _root?.Privacy.PurgeCaptures();
        _overlay.Close();
        if (_root is not null)
        {
            await _root.DisposeAsync();
        }
    }

    private void PromptBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = StartTaskAsync();
        }
    }

    private async Task StartTaskAsync()
    {
        if (_root is null)
        {
            return;
        }

        var prompt = PromptBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            SetStatus("Type or speak a request");
            return;
        }

        if (!_root.Llm.Status.ModelPresent)
        {
            SetStatus("Model missing");
            MessageBox.Show(this,
                "The Gemma 4 GGUF model is not installed. Place gemma-4-E2B_q4_0-it.gguf in the local models folder. The application will not download weights.",
                "Model required");
            return;
        }

        if (_busy)
        {
            _root.Orchestrator.Steer(prompt);
            PromptBox.Clear();
            SetStatus("Steering");
            return;
        }

        _busy = true;
        _runCts = new CancellationTokenSource();
        StopButton.Visibility = Visibility.Visible;
        SetStatus("Working");
        PromptBox.Clear();
        _root.Takeover.Start();
        await _root.Pointer.ShowAsync();
        StartSessionListening();
        try
        {
            var task = await Task.Run(() => _root.Orchestrator.RunAsync(prompt, _runCts.Token));
            SetStatus(string.IsNullOrWhiteSpace(task.Report) ? task.State.ToString() : task.Report);
        }
        finally
        {
            _busy = false;
            _listenCts?.Cancel();
            _root.Takeover.Stop();
            await _root.Pointer.HideAsync();
            _root.Privacy.PurgeCaptures();
            StopButton.Visibility = Visibility.Collapsed;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _runCts?.Cancel();
        _root?.EmergencyStop.RequestStop("Stop button");
    }

    private async void Mic_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null)
        {
            return;
        }

        if (!_root.Permissions.Settings.EnableVoice)
        {
            SetStatus("Voice is off");
            MessageBox.Show(this, "Voice is disabled. Enable it in Settings. You can still type in the bar.", "Voice");
            return;
        }

        try
        {
            SetStatus("Listening");
            var text = await _root.Speech.RecognizePushToTalkAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            _root.Privacy.PurgeCaptures();
            if (_busy && !string.IsNullOrWhiteSpace(text))
            {
                _root.Orchestrator.Steer(text);
                SetStatus("Steering");
                return;
            }

            PromptBox.Text = text;
            SetStatus("Ready");
            if (!string.IsNullOrWhiteSpace(text))
            {
                await StartTaskAsync();
            }
        }
        catch (Exception ex)
        {
            SetStatus("Voice unavailable");
            MessageBox.Show(this, ex.Message, "Voice");
        }
    }

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null)
        {
            return;
        }

        var menu = new ContextMenu();
        menu.Items.Add(CreateMenuItem("Settings", async () =>
        {
            var snapshot = _root.Resources.Capture(_root.Llm.Status.Loaded, _root.Llm.ProcessId);
            var dialog = new SettingsWindow(_root.Permissions.Settings) { Owner = this };
            dialog.SetResourceText(
                $"RAM combined {snapshot.CombinedWorkingSetBytes / (1024 * 1024)} MB | CPU app {snapshot.AppCpuPercent:0.0}% | model {(_root.Llm.Status.Loaded ? "loaded" : "unloaded")}");
            if (dialog.ShowDialog() == true)
            {
                await _root.SaveSettingsAsync(dialog.Settings);
            }

            await Task.CompletedTask;
        }));
        menu.Items.Add(CreateMenuItem("Clear annotations", () =>
        {
            _overlay.ClearAnnotations();
            return Task.CompletedTask;
        }));
        menu.Items.Add(CreateMenuItem("Unload model", async () =>
        {
            await _root.Llm.UnloadAsync(CancellationToken.None);
            SetStatus("Model unloaded");
        }));
        menu.Items.Add(CreateMenuItem("Quit", () =>
        {
            Close();
            return Task.CompletedTask;
        }));
        menu.IsOpen = true;
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => HideBar();

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBox or Button)
        {
            return;
        }

        DragMove();
        SnapToTopEdge();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (now - _lastEscapeUtc <= TimeSpan.FromSeconds(1))
        {
            _runCts?.Cancel();
            _root?.EmergencyStop.RequestStop("Escape twice");
            _lastEscapeUtc = DateTime.MinValue;
        }
        else
        {
            _lastEscapeUtc = now;
        }
    }

    private void HandleTakeover()
    {
        if (!_busy || _root is null)
        {
            return;
        }

        _root.Orchestrator.Pause();
        SetStatus("You took over. Type or speak to continue.");
    }

    private void StartSessionListening()
    {
        if (_root is null || !_root.Permissions.Settings.EnableVoice || !_root.Speech.RecognitionAvailable)
        {
            return;
        }

        var snapshot = _root.Resources.Capture(_root.Llm.Status.Loaded, _root.Llm.ProcessId);
        if (snapshot.MemoryPressure)
        {
            return;
        }

        _listenCts = new CancellationTokenSource();
        var token = _listenCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested && _busy)
            {
                try
                {
                    var text = await _root.Speech.RecognizePushToTalkAsync(TimeSpan.FromSeconds(4), token).ConfigureAwait(false);
                    _root.Privacy.PurgeCaptures();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        _root.Orchestrator.Steer(text);
                        Dispatcher.Invoke(() => SetStatus("Steering"));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    break;
                }
            }
        }, token);
    }

    private void ToggleBar()
    {
        if (IsVisible)
        {
            HideBar();
        }
        else
        {
            Show();
            PlaceTopCenter();
            Activate();
            PromptBox.Focus();
        }
    }

    private void HideBar()
    {
        Hide();
        _overlay.ShowCaption(string.Empty);
    }

    private void PlaceTopCenter()
    {
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
        Top = SystemParameters.WorkArea.Top + 12;
    }

    private void SnapToTopEdge()
    {
        Top = SystemParameters.WorkArea.Top + 12;
        var center = SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2;
        if (Left + Width / 2 < center - 180)
        {
            Left = SystemParameters.WorkArea.Left + 16;
        }
        else if (Left + Width / 2 > center + 180)
        {
            Left = SystemParameters.WorkArea.Right - Width - 16;
        }
        else
        {
            Left = center - Width / 2;
        }
    }

    private void SetStatus(string message)
    {
        StatusPill.Text = message;
        _overlay.ShowCaption(message);
    }

    private void RefreshResources()
    {
        if (_root is null)
        {
            return;
        }

        var snapshot = _root.Resources.Capture(_root.Llm.Status.Loaded, _root.Llm.ProcessId);
        if (snapshot.MemoryPressure && !_busy)
        {
            StatusPill.ToolTip = $"Low memory: {snapshot.SystemAvailableBytes / (1024 * 1024)} MB free";
        }
    }

    private static MenuItem CreateMenuItem(string header, Func<Task> action)
    {
        var item = new MenuItem { Header = header };
        item.Click += async (_, _) => await action();
        return item;
    }
}
