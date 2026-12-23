using TaskBoard.Models;

namespace TaskBoard.Widgets;

/// <summary>Opens a card's links and says so when that fails. Shared by the card on the board and the card view.</summary>
internal static class LinkActions
{
    /// <summary>
    /// Opens a resource. A file or folder that no longer exists is only reported here, when it is clicked,
    /// and a program or script is run only after the person confirms.
    /// </summary>
    public static void OpenResource(IWin32Window? owner, string value)
    {
        switch (ResourceOpener.TryOpen(value, path => ConfirmProgram(owner, path)))
        {
            case OpenResult.NotFound:
                ShowFailed(owner, "This file or folder could not be found:\n\n" + ResourceOpener.Clean(value) +
                                  "\n\nIt may have been moved, renamed or deleted, or its drive may not be connected.");
                break;
            case OpenResult.Failed:
                ShowFailed(owner, ResourceOpener.IsPath(value)
                    ? "Windows could not open this file or folder:\n\n" + ResourceOpener.Clean(value)
                    : "Could not open the link in your browser.");
                break;
        }
    }

    public static void OpenRepo(IWin32Window? owner, string repo)
    {
        if (!ResourceOpener.TryOpenRepo(repo)) ShowFailed(owner, "Could not open the link in your browser.");
    }

    private static void ShowFailed(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, "Task Board", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static bool ConfirmProgram(IWin32Window? owner, string path) =>
        MessageBox.Show(owner,
            "This will run a program or script:\n\n" + path + "\n\nOnly continue if you trust it. Run it?",
            "Task Board", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        == DialogResult.Yes;
}
