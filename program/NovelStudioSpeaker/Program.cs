namespace NovelStudio.Speaker;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var form = new Form { Text = "Novel Studio" };
        Application.Run(form);
    }
}
