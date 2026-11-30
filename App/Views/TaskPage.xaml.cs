using EmberInstaller.Logic;
using EmberInstaller.Services;

namespace EmberInstaller.Views;

/// <summary>Runs one task (setup or the startup task) with live progress, its log, pause/resume and recovery.</summary>
public partial class TaskPage : ContentPage
{
    /// <summary>What the next TaskPage shows: a title and a factory for its runner.</summary>
    public static (string Title, Func<TaskRunner> Create, bool AutoStart)? Next;

    private readonly TaskRunner _runner;
    private CancellationTokenSource? _cts;
    private bool _running;

    public TaskPage()
    {
        InitializeComponent();
        var (title, create, autoStart) = Next ?? throw new InvalidOperationException("No task to show");
        Next = null;
        TitleLabel.Text = title;
        _runner = create();
        _runner.Changed += state => MainThread.BeginInvokeOnMainThread(() => Show(state));
        _runner.ProgressChanged += text => MainThread.BeginInvokeOnMainThread(() => ProgressLabel.Text = text);
        Show(_runner.LoadOrCreate());
        RunButton.Text = _runner.HasUnfinished ? "Resume" : "Start";
        if (autoStart) Dispatcher.Dispatch(() => OnRun(null, EventArgs.Empty));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AppLog.Line += OnLog;
    }

    protected override void OnDisappearing()
    {
        AppLog.Line -= OnLog;
        base.OnDisappearing();
    }

    private void OnLog(string line) => MainThread.BeginInvokeOnMainThread(() =>
    {
        var text = (LogLabel.Text ?? "") + line + "\n";
        LogLabel.Text = text.Length > 30000 ? text[^30000..] : text;
        _ = LogScroll.ScrollToAsync(LogLabel, ScrollToPosition.End, false);
    });

    private void Show(TaskState state)
    {
        StepList.Clear();
        foreach (var step in state.Steps)
        {
            var (mark, color) = step.Status switch
            {
                StepStatus.Done => ("✓", "Light"),
                StepStatus.Running => ("▶", "ExtraLight"),
                StepStatus.Failed => ("✖", "Light"),
                StepStatus.Skipped => ("–", "MidGray"),
                _ => ("·", "MidGray"),
            };
            StepList.Add(new Label
            {
                Text = $"{mark}  {step.Title}" + (step.Message != null ? $" — {step.Message}" : ""),
                TextColor = (Color)Application.Current!.Resources[color],
                LineBreakMode = LineBreakMode.WordWrap,
            });
        }

        RestoreButton.IsVisible = state.Status == RunStatus.Failed && !_running;
        if (state.Status == RunStatus.Failed && state.Error != null) ProgressLabel.Text = state.Error;
    }

    private async void OnRun(object? sender, EventArgs e)
    {
        if (_running) return;
        _running = true;
        _cts = new CancellationTokenSource();
        RunButton.IsEnabled = false;
        PauseButton.IsVisible = true;
        RestoreButton.IsVisible = false;
        DeviceDisplay.Current.KeepScreenOn = true;
        try
        {
            var state = await Task.Run(() => _runner.RunAsync(_cts.Token));
            RunButton.Text = state.Status switch
            {
                RunStatus.Done => "Run again",
                RunStatus.Failed => "Retry",
                _ => "Resume",
            };
            if (state.Status == RunStatus.Done) ProgressLabel.Text = "Finished.";
            Show(state);
        }
        catch (Exception ex)
        {
            ProgressLabel.Text = "The task stopped: " + ex.Message;
            AppLog.Write("Task stopped: " + ex);
            RunButton.Text = "Retry";
        }
        finally
        {
            _running = false;
            RunButton.IsEnabled = true;
            PauseButton.IsVisible = false;
            DeviceDisplay.Current.KeepScreenOn = false;
            RestoreButton.IsVisible = _runner.LoadOrCreate().Status == RunStatus.Failed;
        }
    }

    private void OnPause(object? sender, EventArgs e)
    {
        _cts?.Cancel();
        ProgressLabel.Text = "Pausing after the current operation...";
    }

    private async void OnRestore(object? sender, EventArgs e)
    {
        Recovery.Plan? plan;
        try
        {
            // Listing backups reads the headset, so it fails when the headset is not connected
            plan = await Recovery.PlanAsync();
        }
        catch (Exception ex)
        {
            ProgressLabel.Text = "Could not read the backups: " + ex.Message;
            AppLog.Write("Restore: could not read the backups: " + ex);
            return;
        }

        if (plan == null)
        {
            await DisplayAlert("No backup", "There is no verified backup to restore yet.", "OK");
            return;
        }

        if (!await DisplayAlert("Restore last good backup", $"Restore {plan.Description}?", "Restore", "Cancel")) return;
        RestoreButton.IsEnabled = RunButton.IsEnabled = false;
        try
        {
            await Task.Run(() => Recovery.RestoreAsync(plan, text => MainThread.BeginInvokeOnMainThread(() => ProgressLabel.Text = text), CancellationToken.None));
            ProgressLabel.Text = "Backup restored.";
        }
        catch (Exception ex)
        {
            ProgressLabel.Text = "Restore failed: " + ex.Message;
            AppLog.Write("Restore failed: " + ex);
        }
        finally
        {
            RestoreButton.IsEnabled = RunButton.IsEnabled = true;
        }
    }

    private async void OnClose(object? sender, EventArgs e)
    {
        if (_running && !await DisplayAlert("Task running", "Pause the task and close? It resumes where it stopped.", "Pause and close", "Keep running")) return;
        _cts?.Cancel();
        await Shell.Current.GoToAsync("..");
    }

    protected override bool OnBackButtonPressed()
    {
        OnClose(null, EventArgs.Empty);
        return true;
    }
}
