using System;
using System.Threading.Tasks;

namespace DataKit.Samples;

/// <summary>
/// Console 示例入口
/// </summary>
internal static class Program
{
    #region 启动示例
    /// <summary>
    /// 输出校验结果，失败时返回非零退出码
    /// </summary>
    /// <returns>成功返回 0，失败返回 1</returns>
    private static async Task<int> Main()
    {
        var result = await Demo.RunAsync();
        Console.WriteLine(result.Report);
        return result.Success ? 0 : 1;
    }
    #endregion
}
