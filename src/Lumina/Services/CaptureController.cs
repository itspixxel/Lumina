using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Lumina.Capture;
using Lumina.Editor;
using Lumina.Views;

namespace Lumina.Services;

/// <summary>Runs a capture end to end and applies the user's after-capture actions.</summary>
public sealed class CaptureController
{
    private bool _busy;

    public bool IsBusy => _busy;

    /// <summary>Raised on the UI thread after a capture has been written to disk.</summary>
    public event Action? Captured;

    public async void Start(CaptureMode mode, int delaySeconds = 0, int settleMs = 0)
    {
        if (_busy) return;
        _busy = true;
        PerfTrace.Begin();
        var hidden = new List<Window>();
        CaptureResult? result = null;
        try
        {
            QuickPreviewWindow.CloseCurrent();
            HideOwnWindows(hidden);
            // Give DWM time to finish hiding windows/menus so they don't end up in the shot.
            if (hidden.Count > 0) settleMs = Math.Max(settleMs, 200);
            if (settleMs > 0) await Task.Delay(settleMs);
            if (delaySeconds > 0) await CountdownWindow.RunAsync(delaySeconds);

            result = await CaptureSession.RunAsync(mode, App.Settings);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Capture");
            LuminaDialog.Alert(null, "Capture failed", ex.Message);
        }
        finally
        {
            foreach (var w in hidden) w.Show();
            _busy = false;
        }

        if (result != null) Handle(result);
    }

    private void Handle(CaptureResult result)
    {
        PerfTrace.Step("handed off");
        var s = App.Settings;
        string? path = null;
        Task? save = null;

        if (s.AutoSave)
        {
            try
            {
                path = OutputService.ReservePath(result.AppName);
                LibraryIndex.SetApp(path, result.AppName);
                save = OutputService.SaveAsync(result.Image, path);
                save.ContinueWith(t =>
                {
                    PerfTrace.Step("saved");
                    if (t.IsFaulted) Log.Error(t.Exception!, "Saving capture");
                    else Application.Current.Dispatcher.BeginInvoke(() => Captured?.Invoke());
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Saving capture");
                path = null;
                save = null;
            }
        }

        ShowAfterCapture(result, path, save);
    }

    /// <summary>Copies the capture and opens the editor or the floating preview, as the settings say.</summary>
    private static void ShowAfterCapture(CaptureResult result, string? path, Task? save)
    {
        var s = App.Settings;
        var copied = s.CopyToClipboard ? ClipboardService.CopyImageAsync(result.Image) : null;
        copied?.ContinueWith(_ => PerfTrace.Step("copied"));

        if (s.OpenEditorAfterCapture)
            EditorWindow.Open(result.Image, path, save, copied);
        else if (s.ShowQuickPreview)
            QuickPreviewWindow.ShowCapture(result.Image, path, save, result.AppName);
    }

    private static void HideOwnWindows(List<Window> hidden)
    {
        if (!App.Settings.HideWindowsDuringCapture) return;
        foreach (var w in Application.Current.Windows.OfType<Window>()
                     .Where(w => w.IsVisible && w is HomeWindow or GalleryWindow or SettingsWindow or EditorWindow).ToList())
        {
            w.Hide();
            hidden.Add(w);
        }
    }

    /// <summary>
    /// Takes a screenshot of <paramref name="command"/>'s area with no overlay or clicks, for the command line,
    /// and completes with the saved file's path once it's on disk. It's always saved, even with auto-save off,
    /// so the caller gets a file.
    /// </summary>
    public async Task<string> ScreenshotAsync(CaptureCommand command)
    {
        if (_busy) throw new CommandException("Lumina is in the middle of another capture.");
        _busy = true;
        var s = App.Settings;
        var hidden = new List<Window>();
        CaptureResult result;
        try
        {
            QuickPreviewWindow.CloseCurrent();
            HideOwnWindows(hidden);
            if (hidden.Count > 0) await Task.Delay(200); // let DWM finish hiding them
            if (command.Delay is double delay and > 0) await Task.Delay(TimeSpan.FromSeconds(delay));
            var area = await command.ResolveAsync();
            var shot = ScreenCapture.CaptureArea(area.Bounds, command.Cursor ?? s.CaptureCursor);
            result = new CaptureResult(shot.Crop(shot.Bounds), area.AppName);
        }
        finally
        {
            foreach (var w in hidden) w.Show();
            _busy = false;
        }

        string path;
        if (command.OutPath is { } outPath)
        {
            path = outPath;
            ProjectStore.Delete(path); // an old edit project for this name would bring back stale markup
        }
        else
        {
            path = OutputService.ReservePath(result.AppName);
            LibraryIndex.SetApp(path, result.AppName);
        }
        try
        {
            await OutputService.SaveAsync(result.Image, path);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Saving capture from the command line");
            throw new CommandException($"Couldn't save {path}: {ex.Message}");
        }
        Captured?.Invoke();
        if (command.OpenEditor) ShowAfterCapture(result, path, Task.CompletedTask);
        return path;
    }

    public void NotifySaved() => Captured?.Invoke();
}
