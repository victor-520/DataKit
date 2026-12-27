using System;
using System.Windows;
using System.Windows.Controls;

namespace DataKit.Samples;

/// <summary>
/// Wpf 示例入口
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
        var app = new Application();
        var output = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = "正在读写…",
        };
        var window = new Window
        {
            Title = "DataKit WPF",
            Width = 740,
            Height = 320,
            Content = output,
            ShowInTaskbar = !verify,
            Opacity = verify ? 0 : 1,
        };
        window.Loaded += async (_, _) =>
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
        app.Run(window);
    }
    #endregion
}
