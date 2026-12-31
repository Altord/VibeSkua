using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Utils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Skua.App.Avalonia.ViewModels.AppLogs;

public partial class LogTabViewModel : ObservableRecipient
{
    public LogTabViewModel(string title, ILogService logService, IDispatcherService dispatcherService, LogType logType)
        : this(title, logService, logType)
    {
    }

    public LogTabViewModel(string title, ILogService logService, LogType logType)
    {
        Messenger.Register<LogTabViewModel, AddLogMessage>(this, AddLog);

        Title = title;
        _logService = logService;
        _logType = logType;
    }

    private readonly ILogService _logService;
    private readonly LogType _logType;
    private readonly ConcurrentQueue<string> _pendingLogs = new();
    private const int MaxPendingLogs = 2048;
    private const int LogsPerUiBatch = 128;
    private int _pendingLogCount;
    private int _logDrainScheduled;

    public string Title { get; }
    public RangedObservableCollection<string> Logs { get; } = new();

    [RelayCommand]
    private void SaveLog()
    {
        Ioc.Default.GetRequiredService<IFileDialogService>().SaveText(LogsToString(Logs));
    }

    [RelayCommand]
    private void ClearLog()
    {
        while (_pendingLogs.TryDequeue(out _))
            Interlocked.Decrement(ref _pendingLogCount);
        if (Volatile.Read(ref _pendingLogCount) < 0)
            Interlocked.Exchange(ref _pendingLogCount, 0);
        _logService.ClearLog(_logType);
        Logs.Clear();
    }

    [RelayCommand]
    private void CopyLog()
    {
        Ioc.Default.GetRequiredService<IClipboardService>().SetText(LogsToString(Logs));
    }

    private void AddLog(LogTabViewModel recipient, AddLogMessage message)
    {
        if (message.LogType != recipient._logType)
            return;

        int pending = Interlocked.Increment(ref recipient._pendingLogCount);
        recipient._pendingLogs.Enqueue(message.Text);
        if (pending > MaxPendingLogs && recipient._pendingLogs.TryDequeue(out _))
            Interlocked.Decrement(ref recipient._pendingLogCount);

        if (Interlocked.Exchange(ref recipient._logDrainScheduled, 1) == 0)
            Dispatcher.UIThread.Post(recipient.DrainPendingLogs);
    }

    private void DrainPendingLogs()
    {
        try
        {
            int drained = 0;
            while (drained < LogsPerUiBatch && _pendingLogs.TryDequeue(out string? message))
            {
                drained++;
                Interlocked.Decrement(ref _pendingLogCount);
                Logs.Add(message);
                if (Logs.Count > 2000)
                    Logs.RemoveAt(0);
            }
        }
        finally
        {
            Volatile.Write(ref _logDrainScheduled, 0);
            if (!_pendingLogs.IsEmpty && Interlocked.Exchange(ref _logDrainScheduled, 1) == 0)
                Dispatcher.UIThread.Post(DrainPendingLogs, DispatcherPriority.Background);
        }
    }

    private static string LogsToString(IEnumerable<string> logs)
    {
        return string.Join(Environment.NewLine, logs);
    }
}
