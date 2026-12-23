using System.Runtime.InteropServices;
using TaskBoard.Core;

namespace TaskBoard;

/// <summary>Runs a step's prompt: finds or asks for the project folder, opens Claude Code there, and records the run.</summary>
/// <param name="guarded">Runs something that shows a dialog, so the board waits with its own work.</param>
internal sealed class PromptRunner(BoardStore store, Action<Action> guarded)
{
    private bool _running;
    private CancellationTokenSource? _trustWait; // set while a run waits for the person to trust its folder

    public async Task RunAsync(Form owner, Guid cardId, Guid stepId)
    {
        if (_trustWait is { } waiting)
        {
            // A new run takes the place of one that waits
            waiting.Cancel();
            while (_running) await Task.Delay(50);
        }
        if (_running) return; // the first one is still opening VS Code
        _running = true;
        try { await RunOnceAsync(owner, cardId, stepId); }
        finally { _running = false; }
    }

    private async Task RunOnceAsync(Form owner, Guid cardId, Guid stepId)
    {
        // Read now, so an edit made after the prompt was queued counts
        if (store.Snapshot().Cards.Find(c => c.Id == cardId && c.Deleted is null) is not { } card
            || Steps.Live(card).Find(s => s.Id == stepId) is not { Prompt.Length: > 0 } step) return;

        // Before asking for a folder that could not be used anyway
        if (ClaudeCode.Missing() is { } missing) { Explain(owner, missing, step.Prompt); return; }
        if (FolderFor(owner, card) is not { } folder) return;

        if (VsCodeTrust.IsTrusted(folder) == false && await WaitForTrustAsync(owner, folder) is var trusted and not true)
        {
            if (trusted == false) Explain(owner, ClaudeResult.NotTrusted, step.Prompt);
            return;
        }

        bool fits = ClaudeCode.Fits(step.Prompt);
        if (!fits)
        {
            bool copied = Copy(step.Prompt);
            Show(owner, copied
                ? "This prompt is too long to hand over, so it was copied.\n\nPaste it into the empty Claude Code tab that opens next."
                : "This prompt is too long to hand over, and it could not be copied. Use Copy on the step, then paste it into Claude Code.");
            if (!copied) return;
        }
        var result = await ClaudeCode.OpenAsync(folder, fits ? step.Prompt : "");
        if (result == ClaudeResult.Opened) store.MarkStepRun(cardId, stepId, DateTimeOffset.UtcNow);
        else Explain(owner, result, step.Prompt);
    }

    /// <summary>Opens the folder so that it can be trusted. False when that did not happen, null when it was called off.</summary>
    private async Task<bool?> WaitForTrustAsync(Form owner, string folder)
    {
        bool go = false;
        guarded(() => go = MessageBox.Show(Alive(owner),
            $"Visual Studio Code does not trust this folder yet, so Claude Code is switched off in it:\n\n{folder}\n\n"
            + "Choose OK to open it. If you trust it, choose Yes when Visual Studio Code asks, or Manage in the Restricted Mode bar at the top "
            + "and then Trust. The prompt is handed over as soon as you have.",
            "Task Board", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK);
        if (!go) return null;
        if (!ClaudeCode.OpenFolder(folder)) return false;

        using var wait = _trustWait = new CancellationTokenSource();
        try
        {
            for (int second = 0; second < 180; second++)
            {
                await Task.Delay(1000, wait.Token);
                if (VsCodeTrust.IsTrusted(folder) == false) continue;
                await Task.Delay(1500, wait.Token); // Claude Code is being switched on
                return true;
            }
            return false;
        }
        catch (OperationCanceledException) { return null; }
        finally { _trustWait = null; }
    }

    /// <summary>The card's folder. When it has none, or it is not there, the person picks one and the card remembers it.</summary>
    private string? FolderFor(Form owner, CardRecord card)
    {
        string? folder = Models.ResourceOpener.ResolvePath(card.Folder);
        if (folder is not null && Directory.Exists(folder)) return folder;
        if (card.Folder.Length > 0)
            Show(owner, $"The project folder could not be found:\n\n{card.Folder}\n\nChoose the folder to use for this card.");

        string? chosen = null;
        guarded(() =>
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = $"Project folder for \"{card.Title}\"", UseDescriptionForTitle = true
            };
            if (dialog.ShowDialog(Alive(owner)) == DialogResult.OK) chosen = dialog.SelectedPath;
        });
        if (chosen is null) return null;
        if (chosen.Length <= Limits.Folder) store.SetFolder(card.Id, chosen);
        return chosen;
    }

    private void Explain(Form owner, ClaudeResult result, string prompt)
    {
        string text = result switch
        {
            ClaudeResult.NoVsCode => "Visual Studio Code could not be found or started on this PC.",
            ClaudeResult.NoExtension => "The Claude Code extension is not installed in Visual Studio Code.",
            ClaudeResult.NotTrusted => "Visual Studio Code still does not trust this folder, so the prompt was not handed over.",
            _ => "The project's Visual Studio Code window did not come to the front, so the prompt was not handed over. "
                + "It could have gone to another project."
        };
        Show(owner, text + (Copy(prompt)
            ? "\n\nThe prompt was copied, so you can paste it into Claude Code yourself."
            : "\n\nThe prompt could not be copied either. Use Copy on the step."));
    }

    private void Show(Form owner, string text) =>
        guarded(() => MessageBox.Show(Alive(owner), text, "Task Board", MessageBoxButtons.OK, MessageBoxIcon.Information));

    /// <summary>The view can have been closed while VS Code was starting.</summary>
    private static Form? Alive(Form owner) => owner is { IsDisposed: false, Visible: true } ? owner : null;

    private static bool Copy(string prompt)
    {
        try
        {
            Clipboard.SetText(prompt.ReplaceLineEndings("\r\n"));
            return true;
        }
        catch (ExternalException) { return false; } // another program holds the clipboard
    }
}
