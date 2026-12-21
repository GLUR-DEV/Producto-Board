using TaskBoard.Views;

namespace TaskBoard;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = SingleInstance.TryClaim();
        if (instance is null) return; // the running copy was asked to show itself

        // The same settings the .csproj lists for the generated ApplicationConfiguration
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.SetDefaultFont(new Font("Segoe UI", 9F));

        Application.Run(new MainForm());
    }
}