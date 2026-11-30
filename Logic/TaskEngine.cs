using System.Text.Json;

namespace EmberInstaller.Logic;

public enum StepStatus
{
    Pending,
    Running,
    Done,
    Failed,
    Skipped,
}

public enum RunStatus
{
    Running,
    Failed,
    Done,
    Cancelled,
}

public sealed class StepRecord
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public StepStatus Status { get; set; }
    public string? Message { get; set; }
}

/// <summary>
/// The saved progress of a multi-step task (setup, the startup task). Written after every change, so a task picks up
/// where it was after the app is killed, the headset sleeps, or the app crashes.
/// </summary>
public sealed class TaskState
{
    public string Kind { get; init; } = "";
    public RunStatus Status { get; set; }
    public List<StepRecord> Steps { get; init; } = [];
    public string? Error { get; set; }

    /// <summary>Values steps hand to later steps (paths, versions, backup ids). Persisted with the state.</summary>
    public Dictionary<string, string> Data { get; init; } = new(StringComparer.Ordinal);

    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }

    public int CurrentIndex => Steps.FindIndex(s => s.Status is StepStatus.Pending or StepStatus.Running or StepStatus.Failed);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static TaskState? Deserialize(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<TaskState>(json, Json);
}

public interface ITaskStore
{
    TaskState? Load(string kind);
    void Save(TaskState state);
    void Clear(string kind);
}

/// <summary>A task store that keeps one JSON file per task kind in a folder.</summary>
public sealed class FileTaskStore(string directory) : ITaskStore
{
    private string PathOf(string kind) => Path.Combine(directory, kind + ".task.json");

    public TaskState? Load(string kind)
    {
        try
        {
            return File.Exists(PathOf(kind)) ? TaskState.Deserialize(File.ReadAllText(PathOf(kind))) : null;
        }
        catch (JsonException)
        {
            return null; // a corrupt state file is treated as no state: the task starts over
        }
    }

    public void Save(TaskState state)
    {
        Directory.CreateDirectory(directory);
        var target = PathOf(state.Kind);
        var temp = target + ".tmp";
        File.WriteAllText(temp, state.Serialize());
        File.Move(temp, target, overwrite: true);
    }

    public void Clear(string kind)
    {
        if (File.Exists(PathOf(kind))) File.Delete(PathOf(kind));
    }
}

public sealed class StepContext(TaskState state, Action<TaskState> save, Action<string> log, Action<string> progress)
{
    public TaskState State => state;

    public string? Get(string key) => state.Data.TryGetValue(key, out var v) ? v : null;

    public string Require(string key) => Get(key) ?? throw new InvalidOperationException($"An earlier step should have recorded '{key}'");

    /// <summary>Records a value for later steps and saves it at once.</summary>
    public void Set(string key, string value)
    {
        state.Data[key] = value;
        save(state);
    }

    public void Log(string line) => log(line);

    /// <summary>The current step's live status line.</summary>
    public void Progress(string text) => progress(text);
}

/// <summary>
/// One step. Steps must be safe to run again: after a crash the step that was running is run from its start.
/// </summary>
public sealed record TaskStep(string Id, string Title, Func<StepContext, CancellationToken, Task> Run, Func<StepContext, bool>? SkipIf = null);

/// <summary>
/// Runs a task's steps in order, saving progress after each one. Resumes a saved state of the same kind with the same
/// steps (from the step that was running or failed); a saved state for a different step list is discarded.
/// Stops at the first failure: the state stays Failed until the user retries or restores a backup.
/// </summary>
public sealed class TaskRunner
{
    private readonly string _kind;
    private readonly IReadOnlyList<TaskStep> _steps;
    private readonly ITaskStore _store;
    private readonly Action<string> _log;
    private readonly Func<DateTimeOffset> _clock;

    public event Action<TaskState>? Changed;
    public event Action<string>? ProgressChanged;

    public TaskRunner(string kind, IReadOnlyList<TaskStep> steps, ITaskStore store, Action<string> log, Func<DateTimeOffset>? clock = null)
    {
        if (steps.Select(s => s.Id).Distinct().Count() != steps.Count) throw new ArgumentException("Step ids must be unique", nameof(steps));
        _kind = kind;
        _steps = steps;
        _store = store;
        _log = log;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The saved state when it belongs to this step list, else a fresh one (not yet saved).</summary>
    public TaskState LoadOrCreate()
    {
        var saved = _store.Load(_kind);
        if (saved != null && saved.Steps.Select(s => s.Id).SequenceEqual(_steps.Select(s => s.Id)) && saved.Status != RunStatus.Done)
            return saved;

        return new TaskState
        {
            Kind = _kind,
            Status = RunStatus.Running,
            StartedAt = _clock(),
            UpdatedAt = _clock(),
            Steps = _steps.Select(s => new StepRecord { Id = s.Id, Title = s.Title, Status = StepStatus.Pending }).ToList(),
        };
    }

    public bool HasUnfinished => _store.Load(_kind) is { Status: not RunStatus.Done } saved
                                 && saved.Steps.Select(s => s.Id).SequenceEqual(_steps.Select(s => s.Id));

    public async Task<TaskState> RunAsync(CancellationToken token = default)
    {
        var state = LoadOrCreate();
        state.Status = RunStatus.Running;
        state.Error = null;
        Save(state);

        var context = new StepContext(state, Save, _log, text => ProgressChanged?.Invoke(text));
        for (int i = state.CurrentIndex; i >= 0 && i < _steps.Count; i = state.CurrentIndex)
        {
            var step = _steps[i];
            var record = state.Steps[i];
            if (token.IsCancellationRequested)
            {
                state.Status = RunStatus.Cancelled;
                Save(state);
                return state;
            }

            if (step.SkipIf?.Invoke(context) == true)
            {
                record.Status = StepStatus.Skipped;
                record.Message = null;
                _log($"Skipped: {step.Title}");
                Save(state);
                continue;
            }

            record.Status = StepStatus.Running;
            record.Message = null;
            Save(state);
            _log($"▶ {step.Title}");
            try
            {
                await step.Run(context, token);
                record.Status = StepStatus.Done;
                Save(state);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                record.Status = StepStatus.Pending; // runs again on resume
                state.Status = RunStatus.Cancelled;
                Save(state);
                _log($"Paused at: {step.Title}");
                return state;
            }
            catch (Exception ex)
            {
                record.Status = StepStatus.Failed;
                record.Message = ex.Message;
                state.Status = RunStatus.Failed;
                state.Error = $"{step.Title}: {ex.Message}";
                Save(state);
                _log($"✖ {step.Title} failed: {ex}");
                return state;
            }
        }

        state.Status = RunStatus.Done;
        Save(state);
        _log("Done.");
        return state;
    }

    /// <summary>Forgets the saved progress, so the next run starts from the first step.</summary>
    public void Reset() => _store.Clear(_kind);

    private void Save(TaskState state)
    {
        state.UpdatedAt = _clock();
        _store.Save(state);
        Changed?.Invoke(state);
    }
}
