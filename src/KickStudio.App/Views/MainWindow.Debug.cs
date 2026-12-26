using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using KickStudio.App.Editor;
using KickStudio.Core.Debugging;
using KickStudio.Core.Tools;

namespace KickStudio.App.Views;

/// <summary>The debugger side of the main window: breakpoints, VICE sessions, stepping and the register and memory panels.</summary>
public partial class MainWindow
{
    private const int RegistersTab = 3;
    private const int MemoryViewerTab = 4;
    private const int MemoryViewerBytes = 512;

    private readonly BreakpointMargin _breakpointMargin = new();
    private readonly ExecutionLineRenderer _executionRenderer = new();
    private DebugSession? _session;
    private SourceLocation? _executionLocation;
    private DebugInfo? _debugInfo;

    private bool IsDebugging => _session is { State: not DebugState.Ended };

    private void InitializeDebugger()
    {
        Editor.TextArea.LeftMargins.Insert(0, _breakpointMargin);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_executionRenderer);
        _breakpointMargin.SetSource(() => _current is null ? [] : LiveBreakpointLines(_current));
        _breakpointMargin.LineClicked += ToggleBreakpoint;
        UpdateDebugMenus();
    }

    private static IEnumerable<int> LiveBreakpointLines(OpenDocument doc)
    {
        doc.Breakpoints.RemoveAll(a => a.IsDeleted);
        return doc.Breakpoints.Select(a => a.Line).Distinct();
    }

    internal IReadOnlyList<int> CurrentBreakpointLines() => _current is null ? [] : LiveBreakpointLines(_current).Order().ToList();

    internal bool HasBreakpointGutter => Editor.TextArea.LeftMargins.Contains(_breakpointMargin);

    private IEnumerable<SourceLocation> AllBreakpoints() =>
        _documents.Values.SelectMany(d => LiveBreakpointLines(d).Select(line => new SourceLocation(d.Path, line))).ToList();

    // ----- Breakpoints -----

    private void OnToggleBreakpoint(object? sender, RoutedEventArgs e)
    {
        if (_current is not null)
        {
            ToggleBreakpoint(Editor.TextArea.Caret.Line);
        }
    }

    internal async void ToggleBreakpoint(int line)
    {
        if (_current is not { } doc || line < 1 || line > doc.Document.LineCount)
        {
            return;
        }

        var location = new SourceLocation(doc.Path, line);
        var existing = doc.Breakpoints.Where(a => !a.IsDeleted && a.Line == line).ToList();
        if (existing.Count > 0)
        {
            doc.Breakpoints.RemoveAll(existing.Contains);
            _breakpointMargin.InvalidateVisual();
            if (IsDebugging)
            {
                await RunDebugCommandAsync(s => s.RemoveLineBreakpointAsync(location));
            }

            return;
        }

        var anchor = doc.Document.CreateAnchor(doc.Document.GetLineByNumber(line).Offset);
        anchor.MovementType = AnchorMovementType.BeforeInsertion;
        doc.Breakpoints.Add(anchor);
        _breakpointMargin.InvalidateVisual();
        if (IsDebugging)
        {
            await RunDebugCommandAsync(async s =>
            {
                if (!await s.AddLineBreakpointAsync(location))
                {
                    SetStatus($"Line {line} has no code in the running build, so that breakpoint won't stop until you rebuild.");
                }
            });
        }
    }

    // ----- Session control -----

    private async void OnStartDebugging(object? sender, RoutedEventArgs e)
    {
        if (_session is { State: DebugState.Paused })
        {
            await RunDebugCommandAsync(s => s.ContinueAsync());
            return;
        }

        if (IsDebugging)
        {
            return;
        }

        await StartDebuggingAsync();
    }

    private async Task StartDebuggingAsync()
    {
        if (_project is { Language.CanDebug: false })
        {
            // BASIC V2 runs in the C64's own interpreter, so there is no code of ours to stop in.
            await RunAsync();
            return;
        }

        if (await BuildAsync() is not { Success: true } || _project is null)
        {
            return;
        }

        if (!File.Exists(_project.DebugDumpPath))
        {
            SetStatus($"The build made no debug information ({Path.GetFileName(_project.DebugDumpPath)}), so debugging can't start.");
            return;
        }

        if (await FindViceAsync() is not { } vice)
        {
            return;
        }

        DebugInfo info;
        try
        {
            info = _project.Language.LoadDebugInfo(_project);
            ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or FormatException or InvalidDataException)
        {
            SetStatus($"Could not read the debug information: {ex.Message}");
            return;
        }

        await CloseViceAsync();
        var port = FreePort();
        try
        {
            _vice = ViceLauncher.Start(vice, _project.RunImagePath, _project.DebugLabelsPath, port,
                _project.Manifest.ViceRunArguments());
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus($"Could not start VICE: {ex.Message}");
            return;
        }

        SetStatus("Starting VICE and connecting the debugger...");
        DebugSession session;
        try
        {
            session = await DebugSession.AttachAsync(port, info, AllBreakpoints(), _vice);
        }
        catch (Exception ex) when (ex is MonitorException or SocketException or IOException or OperationCanceledException)
        {
            SetStatus($"Could not connect to VICE's monitor: {ex.Message}");
            if (!_vice.HasExited)
            {
                _vice.Kill(entireProcessTree: true);
            }

            return;
        }

        _debugInfo = info;
        _session = session;
        session.Paused += p => Dispatcher.UIThread.Post(() => OnDebugPaused(session, p));
        session.Resumed += () => Dispatcher.UIThread.Post(() => OnDebugResumed(session));
        session.Ended += () => Dispatcher.UIThread.Post(() => OnDebugEnded(session));
        session.Message += m => Dispatcher.UIThread.Post(() => OutputBox.Text += m + Environment.NewLine);
        if (session.State == DebugState.Paused && session.LastPause is { } early)
        {
            OnDebugPaused(session, early);
        }

        UpdateDebugMenus();
        if (session.State == DebugState.Running)
        {
            SetStatus("Debugging. Set breakpoints in the gutter (F9), or pause with F6.");
        }
    }

    private async void OnStopDebugging(object? sender, RoutedEventArgs e) => await StopDebuggingAsync();

    private async Task StopDebuggingAsync()
    {
        if (_session is { } session)
        {
            await session.StopAsync();
            await session.DisposeAsync();
        }
    }

    private void EndDebuggingOnClose()
    {
        if (_session is { } session)
        {
            _ = session.StopAsync();
        }
    }

    private async void OnPause(object? sender, RoutedEventArgs e) => await RunDebugCommandAsync(s => s.PauseAsync());

    private async void OnStepInto(object? sender, RoutedEventArgs e) => await StepAsync(s => s.StepIntoAsync());

    private async void OnStepOver(object? sender, RoutedEventArgs e) => await StepAsync(s => s.StepOverAsync());

    private async void OnStepOut(object? sender, RoutedEventArgs e) => await StepAsync(s => s.StepOutAsync());

    private async Task StepAsync(Func<DebugSession, Task> step)
    {
        if (_session is { State: DebugState.Paused })
        {
            await RunDebugCommandAsync(step);
        }
    }

    private async Task RunDebugCommandAsync(Func<DebugSession, Task> command)
    {
        if (_session is not { State: not DebugState.Ended } session)
        {
            return;
        }

        try
        {
            await command(session);
        }
        catch (Exception ex) when (ex is MonitorException or IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetStatus($"Debugger: {ex.Message}");
        }
    }

    // ----- Session events (UI thread) -----

    private void OnDebugPaused(DebugSession session, PauseInfo pause)
    {
        if (session != _session)
        {
            return;
        }

        var location = pause.Location is { } l && File.Exists(l.File) ? l : null;
        _executionLocation = location;
        if (location is not null)
        {
            OpenFile(location.File);
            Editor.ScrollToLine(location.Line);
            Editor.TextArea.Caret.Line = location.Line;
        }

        UpdateDebugMarkers();
        ShowRegisters(pause);
        BottomTabs.SelectedIndex = BottomTabs.SelectedIndex == MemoryViewerTab ? MemoryViewerTab : RegistersTab;
        _ = RefreshMemoryViewerAsync();

        var where = location is null
            ? (pause.Location is { } jar ? $"in {jar.File} line {jar.Line}" : "where there is no source")
            : $"at {Path.GetFileName(location.File)} line {location.Line}";
        SetStatus($"Paused at ${pause.Cpu.PC:X4} {where} ({Describe(pause)}).");
        UpdateDebugMenus();
        Activate();
    }

    private void OnDebugResumed(DebugSession session)
    {
        if (session != _session)
        {
            return;
        }

        _executionLocation = null;
        UpdateDebugMarkers();
        SetStatus("Running in VICE. Pause with F6.");
        UpdateDebugMenus();
    }

    private void OnDebugEnded(DebugSession session)
    {
        if (session != _session)
        {
            return;
        }

        _session = null;
        _executionLocation = null;
        UpdateDebugMarkers();
        UpdateDebugMenus();
        SetStatus("Debugging ended.");
    }

    private static string Describe(PauseInfo pause) => pause.Reason switch
    {
        PauseReason.Breakpoint => "breakpoint",
        PauseReason.Watchpoint when pause.Checkpoint is { } c => c.Start == c.End ? $"watch ${c.Start:X4}" : $"watch ${c.Start:X4}-${c.End:X4}",
        PauseReason.Watchpoint => "watch",
        PauseReason.Step => "step",
        PauseReason.Jam => "the CPU jammed",
        _ => "paused",
    };

    private void UpdateDebugMarkers()
    {
        var line = _executionLocation is { } l && _current is not null && DebugInfo.SamePath(l.File, _current.Path) ? l.Line : (int?)null;
        _breakpointMargin.CurrentLine = line;
        _executionRenderer.Line = line;
        Editor.TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Background);
    }

    private void UpdateDebugMenus()
    {
        var paused = _session is { State: DebugState.Paused };
        var running = _session is { State: DebugState.Running };
        StartDebugMenu.Header = paused ? "_Continue" : "_Start Debugging";
        StartDebugMenu.IsEnabled = !running;
        PauseMenu.IsEnabled = running;
        StopMenu.IsEnabled = paused || running;
        StepIntoMenu.IsEnabled = paused;
        StepOverMenu.IsEnabled = paused;
        StepOutMenu.IsEnabled = paused;
    }

    // ----- Registers and memory -----

    private void ShowRegisters(PauseInfo pause)
    {
        var c = pause.Cpu;
        var label = _debugInfo?.FindLabel(c.PC) is { } name ? $"  ({name})" : string.Empty;
        var raster = c.RasterLine is { } lin ? lin.ToString(CultureInfo.InvariantCulture) : "-";
        var cycle = c.Cycle is { } cyc ? cyc.ToString(CultureInfo.InvariantCulture) : "-";
        RegistersText.Text =
            "PC    A   X   Y   SP   NV-BDIZC   Raster  Cycle\n" +
            string.Create(CultureInfo.InvariantCulture,
                $"{c.PC:X4}  {c.A:X2}  {c.X:X2}  {c.Y:X2}  {c.SP:X2}   {c.FlagText}   {raster,-6}  {cycle}{label}\n\n") +
            string.Create(CultureInfo.InvariantCulture, $"A = {c.A} ({c.A:X2}),  X = {c.X},  Y = {c.Y}\n") +
            $"Stopped by {Describe(pause)}.";
    }

    private void OnMemoryAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = RefreshMemoryViewerAsync();
            e.Handled = true;
        }
    }

    private async void OnMemoryGo(object? sender, RoutedEventArgs e) => await RefreshMemoryViewerAsync();

    private async Task RefreshMemoryViewerAsync()
    {
        if (!HexDump.TryParseAddress(MemoryAddressBox.Text ?? string.Empty, _debugInfo, out var start))
        {
            MemoryViewerStatus.Text = "Use hex ($0400), decimal (#1024) or a label.";
            return;
        }

        if (_session is not { State: not DebugState.Ended } session)
        {
            MemoryViewerStatus.Text = "Start debugging (F5) to read memory.";
            return;
        }

        var end = (ushort)Math.Min(0xffff, start + MemoryViewerBytes - 1);
        try
        {
            var data = await session.ReadMemoryAsync(start, end);
            MemoryViewerText.Text = HexDump.Format(start, data);
            MemoryViewerStatus.Text = session.State == DebugState.Running ? "Read while running (a snapshot)." : string.Empty;
        }
        catch (Exception ex) when (ex is MonitorException or IOException or InvalidOperationException or ObjectDisposedException)
        {
            MemoryViewerStatus.Text = ex.Message;
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
