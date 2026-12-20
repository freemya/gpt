namespace GptLocal.AgentDesktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "GPT Local Agent 无法安全启动。\n\n" + ex.Message +
                "\n\n本版本要求 D 盘可用，不会自动改用 C 盘保存程序数据。",
                "启动被安全策略阻止",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
