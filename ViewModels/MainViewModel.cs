using System.Collections.ObjectModel;
using System.Windows.Input;
using PlanKanban.Models;
using PlanKanban.Services;

namespace PlanKanban.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AppData _data;
    private readonly DebouncedSaver _saver;
    private string _newGoalText = "";

    public ObservableCollection<GoalItem> Goals { get; }
    public ObservableCollection<GoalItem> History { get; }
    public ObservableCollection<GoalItem> Archive { get; }
    public AppSettings Settings => _data.Settings;
    public event Action? StatsChanged;

    public GoalItem? CurrentGoal => Goals.FirstOrDefault(g => !g.IsDone);

    public bool HasCurrentGoal => CurrentGoal != null;

    private void SyncCurrentFlags()
    {
        var cur = CurrentGoal;
        foreach (var g in Goals)
        {
            g.IsCurrent = (g == cur);
        }
    }

    private void EmitDerivedProps()
    {
        OnPropertyChanged(nameof(CurrentGoal));
        OnPropertyChanged(nameof(HasCurrentGoal));
        SyncCurrentFlags();
    }

    public string NewGoalText
    {
        get => _newGoalText;
        set => Set(ref _newGoalText, value);
    }

    public MainViewModel(AppData data, DebouncedSaver saver)
    {
        _data = data;
        _saver = saver;
        Goals = new ObservableCollection<GoalItem>(data.Goals);
        History = new ObservableCollection<GoalItem>(data.History ?? new());
        Archive = new ObservableCollection<GoalItem>(data.Archive ?? new());
        foreach (var g in Goals) { g.PropertyChanged += OnGoalChanged; }
        SyncCurrentFlags();
        Goals.CollectionChanged += (_, _) =>
        {
            ScheduleSave();
            StatsChanged?.Invoke();
            EmitDerivedProps();
        };
        Archive.CollectionChanged += (_, _) => { ScheduleSave(); StatsChanged?.Invoke(); };
    }

    private void OnGoalChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GoalItem.IsEditing)) ScheduleSave();
        if (e.PropertyName == nameof(GoalItem.IsDone))
        {
            StatsChanged?.Invoke();
            EmitDerivedProps();
        }
        if (e.PropertyName == nameof(GoalItem.Title) && sender is GoalItem g && g == CurrentGoal)
            OnPropertyChanged(nameof(CurrentGoal));
    }

    private void ScheduleSave()
    {
        _data.Goals = Goals.ToList();
        _data.History = History.ToList();
        _data.Archive = Archive.ToList();
        _saver.Schedule(_data);
    }

    // ----- 命令 -----
    public ICommand AddGoalCommand => new RelayCommand(_ =>
    {
        var text = NewGoalText?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var g = new GoalItem { Title = text };
        g.PropertyChanged += OnGoalChanged;
        Goals.Add(g);
        NewGoalText = "";
        ScheduleSave();
    });

    public ICommand InsertGoalCommand => new RelayCommand(idx =>
    {
        var text = NewGoalText?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var g = new GoalItem { Title = text };
        g.PropertyChanged += OnGoalChanged;
        int at = idx is int i ? i : Goals.Count;
        if (at < 0) at = 0;
        if (at > Goals.Count) at = Goals.Count;
        Goals.Insert(Math.Clamp(at, 0, Goals.Count), g);
        NewGoalText = "";
        ScheduleSave();
    });

    public ICommand DeleteGoalCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            g.PropertyChanged -= OnGoalChanged;
            Goals.Remove(g);
            // 移入历史，保留可恢复
            History.Insert(0, g);
            if (History.Count > 200) History.RemoveAt(History.Count - 1);
            ScheduleSave();
        }
    });

    public ICommand RestoreFromHistoryCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            History.Remove(g);
            g.IsDone = false;
            g.PropertyChanged += OnGoalChanged;
            Goals.Add(g);
            ScheduleSave();
        }
    });

    public ICommand ClearHistoryCommand => new RelayCommand(_ =>
    {
        History.Clear();
        ScheduleSave();
    });

    public ICommand ToggleDoneCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g) g.IsDone = !g.IsDone;
    });

    public ICommand PinToTopCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            int i = Goals.IndexOf(g);
            if (i > 0) { Goals.Move(i, 0); ScheduleSave(); }
        }
    });

    public ICommand StartEditCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g) { foreach (var x in Goals) x.IsEditing = false; g.IsEditing = true; }
    });

    public ICommand ConfirmEditCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g) { g.IsEditing = false; ScheduleSave(); }
    });

    public ICommand ArchiveCompletedCommand => new RelayCommand(_ =>
    {
        var done = Goals.Where(x => x.IsDone).ToList();
        foreach (var d in done)
        {
            d.PropertyChanged -= OnGoalChanged;
            Goals.Remove(d);
            // 固化完成时间戳
            d.ArchivedAt = DateTime.UtcNow;
            Archive.Insert(0, d);
            if (Archive.Count > 1000) Archive.RemoveAt(Archive.Count - 1);
        }
        ScheduleSave();
    });

    public ICommand RestoreFromArchiveCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            Archive.Remove(g);
            g.ArchivedAt = null;
            g.IsDone = false;
            g.PropertyChanged += OnGoalChanged;
            Goals.Add(g);
            ScheduleSave();
        }
    });

    public ICommand ClearArchiveCommand => new RelayCommand(_ =>
    {
        Archive.Clear();
        ScheduleSave();
    });

    public ICommand MoveUpCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            int i = Goals.IndexOf(g);
            if (i > 0) { Goals.Move(i, i - 1); ScheduleSave(); }
        }
    });

    public ICommand MoveDownCommand => new RelayCommand(p =>
    {
        if (p is GoalItem g)
        {
            int i = Goals.IndexOf(g);
            if (i >= 0 && i < Goals.Count - 1) { Goals.Move(i, i + 1); ScheduleSave(); }
        }
    });

    // ===== IPC（本地 Agent 接入）=====
    // 这些方法只在 UI 线程被调用（由 AgentIpcServer 经 Dispatcher.Invoke 转过来），
    // 因此可安全操作 ObservableCollection。返回 IpcResponse 给 CLI。

    public IpcResponse IpcList()
    {
        var list = Goals.Select(g => ToView(g)).ToList();
        return IpcResponse.OkResult(list);
    }

    private static GoalView ToView(GoalItem g) => new()
    {
        Id = g.Id.ToString("N"),
        Title = g.Title,
        IsDone = g.IsDone,
        IsCurrent = g.IsCurrent,
        Tag = string.IsNullOrEmpty(g.Tag) ? null : g.Tag,
        Note = string.IsNullOrEmpty(g.Note) ? null : g.Note,
        DueDate = g.DueDate,
        ArchivedAt = g.ArchivedAt,
    };

    private static bool Matches(GoalItem g, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var key = id.Trim();
        if (Guid.TryParse(key, out var guid)) return g.Id == guid;
        // 允许短 id（前 8 位前缀）
        return g.Id.ToString("N").StartsWith(key, StringComparison.OrdinalIgnoreCase);
    }

    private GoalItem? FindById(string? id) => Goals.FirstOrDefault(g => Matches(g, id));

    public IpcResponse IpcAdd(string? title, bool insertTop)
    {
        var t = title?.Trim();
        if (string.IsNullOrEmpty(t)) return IpcResponse.Fail("title required");
        var g = new GoalItem { Title = t };
        g.PropertyChanged += OnGoalChanged;
        if (insertTop) Goals.Insert(0, g);
        else Goals.Add(g);
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N"), title = g.Title });
    }

    public IpcResponse IpcSetDone(string? id, bool done)
    {
        var g = FindById(id);
        if (g == null) return IpcResponse.Fail("id not found");
        g.IsDone = done;
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N"), done = g.IsDone });
    }

    public IpcResponse IpcToggleDone(string? id)
    {
        var g = FindById(id);
        if (g == null) return IpcResponse.Fail("id not found");
        g.IsDone = !g.IsDone;
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N"), done = g.IsDone });
    }

    public IpcResponse IpcPin(string? id)
    {
        var g = FindById(id);
        if (g == null) return IpcResponse.Fail("id not found");
        int i = Goals.IndexOf(g);
        if (i > 0) Goals.Move(i, 0);
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N") });
    }

    public IpcResponse IpcEdit(string? id, string? title)
    {
        var g = FindById(id);
        if (g == null) return IpcResponse.Fail("id not found");
        var t = title?.Trim();
        if (string.IsNullOrEmpty(t)) return IpcResponse.Fail("title required");
        g.Title = t;
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N"), title = g.Title });
    }

    public IpcResponse IpcDelete(string? id)
    {
        var g = FindById(id);
        if (g == null) return IpcResponse.Fail("id not found");
        g.PropertyChanged -= OnGoalChanged;
        Goals.Remove(g);
        History.Insert(0, g);
        if (History.Count > 200) History.RemoveAt(History.Count - 1);
        ScheduleSave();
        return IpcResponse.OkResult(new { id = g.Id.ToString("N"), movedToHistory = true });
    }

    // ---- 与界面“归档 / 历史 / 恢复”对齐的 IPC 动作 ----

    public IpcResponse IpcHistory() => IpcResponse.OkResult(History.Select(ToView).ToList());

    public IpcResponse IpcArchiveList() => IpcResponse.OkResult(Archive.Select(ToView).ToList());

    public IpcResponse IpcArchiveCompleted()
    {
        var done = Goals.Where(x => x.IsDone).ToList();
        foreach (var d in done)
        {
            d.PropertyChanged -= OnGoalChanged;
            Goals.Remove(d);
            d.ArchivedAt = DateTime.UtcNow;
            Archive.Insert(0, d);
            if (Archive.Count > 1000) Archive.RemoveAt(Archive.Count - 1);
        }
        ScheduleSave();
        return IpcResponse.OkResult(new { archived = done.Count });
    }

    public IpcResponse IpcRestore(string? id)
    {
        var fromHistory = History.FirstOrDefault(g => Matches(g, id));
        if (fromHistory != null)
        {
            History.Remove(fromHistory);
            fromHistory.IsDone = false;
            fromHistory.PropertyChanged += OnGoalChanged;
            Goals.Add(fromHistory);
            ScheduleSave();
            return IpcResponse.OkResult(new { id = fromHistory.Id.ToString("N"), from = "history" });
        }

        var fromArchive = Archive.FirstOrDefault(g => Matches(g, id));
        if (fromArchive != null)
        {
            Archive.Remove(fromArchive);
            fromArchive.ArchivedAt = null;
            fromArchive.IsDone = false;
            fromArchive.PropertyChanged += OnGoalChanged;
            Goals.Add(fromArchive);
            ScheduleSave();
            return IpcResponse.OkResult(new { id = fromArchive.Id.ToString("N"), from = "archive" });
        }

        return IpcResponse.Fail("id not found in history/archive");
    }

    public IpcResponse IpcClearHistory()
    {
        var n = History.Count;
        History.Clear();
        ScheduleSave();
        return IpcResponse.OkResult(new { cleared = n });
    }

    public IpcResponse IpcClearArchive()
    {
        var n = Archive.Count;
        Archive.Clear();
        ScheduleSave();
        return IpcResponse.OkResult(new { cleared = n });
    }
}