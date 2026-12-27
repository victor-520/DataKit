using System;
using System.Windows.Forms;

namespace DataKit.Samples;

/// <summary>
/// WinForms 示例入口
/// </summary>
internal static class Program
{
    #region 启动示例
    /// <summary>
    /// 窗口就绪后执行读写，自动验证模式完成后退出
    /// </summary>
    /// <param name="args">传入 --verify 可自动关闭窗口</param>
    [STAThread]
    private static void Main(string[] args)
    {
        bool verify = Array.IndexOf(args, "--verify") >= 0;
        Application.EnableVisualStyles();
        using var window = new Form
        {
            Text = "DataKit WinForms",
            Width = 740,
            Height = 320,
            ShowInTaskbar = !verify,
            Opacity = verify ? 0 : 1,
        };
        var output = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Both,
            Text = "正在读写…",
        };
        window.Controls.Add(output);
        window.Shown += async (_, _) =>
        {
            var result = await Demo.RunAsync();
            output.Text = result.Report;
            Environment.ExitCode = result.Success ? 0 : 1;
            if (verify)
            {
                Console.WriteLine(result.Report);
                window.Close();
            }
        };
        Application.Run(window);
    }
    #endregion
}
