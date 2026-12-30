using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using DataKit.Core.Tabular;

namespace DataKit.Csv;

/// <summary>
/// 在建立布局时绑定公开属性，普通引用类型每行只调用委托
/// </summary>
internal static class CsvAccess
{
    #region 属性绑定
    /// <summary>
    /// 只沿白名单路径前进，循环对象也不会递归枚举
    /// </summary>
    /// <param name="members">根类型的可读属性</param>
    /// <param name="name">属性名或路径</param>
    /// <param name="flatten">是否按点拆分路径</param>
    /// <param name="converted">末级是否有字段转换器</param>
    /// <returns>遇到空节点时返回空值的读取委托</returns>
    internal static Func<object, object?> Getter(
        PropertyInfo[] members,
        string name,
        bool flatten,
        bool converted
    )
    {
        var parts = flatten ? name.Split('.') : new[] { name };
        if (parts.Length > 8)
            throw new ArgumentException("成员路径最多八段。");
        var steps = new Func<object, object?>[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var property =
                members.SingleOrDefault(p => p.Name == parts[i])
                ?? throw new ArgumentException("找不到可读属性：" + name);
            steps[i] = property.DeclaringType!.IsValueType
                ? property.GetValue
                : Bind<Func<object, object?>>(property, nameof(Read));
            var type = property.PropertyType;
            if (i + 1 < parts.Length)
                members = ColumnBinding.Members(type, false);
            if (
                flatten
                && type != typeof(string)
                && typeof(IEnumerable).IsAssignableFrom(type)
                && (i != parts.Length - 1 || !converted)
            )
                throw new ArgumentException("集合仅可作为带转换器的末级属性。");
        }
        if (steps.Length == 1)
            return steps[0];
        return record =>
        {
            object? current = record;
            foreach (var step in steps)
            {
                if (current == null)
                    return null;
                current = step(current);
            }
            return current;
        };
    }

    /// <summary>
    /// 结构体需要修改装箱实例，保留反射赋值语义
    /// </summary>
    /// <param name="property">已验证的公开属性</param>
    /// <returns>写入目标实例的委托</returns>
    internal static Action<object, object?> Setter(PropertyInfo property) =>
        property.DeclaringType!.IsValueType
            ? property.SetValue
            : Bind<Action<object, object?>>(property, nameof(Write));

    /// <summary>
    /// 每个布局只为选中的成员构造一次强类型访问器
    /// </summary>
    /// <typeparam name="T">目标委托类型</typeparam>
    /// <param name="property">已验证的公开属性</param>
    /// <param name="method">泛型访问器工厂名</param>
    /// <returns>绑定后的访问器</returns>
    private static T Bind<T>(PropertyInfo property, string method) =>
        (T)
            typeof(CsvAccess)
                .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(property.DeclaringType!, property.PropertyType)
                .Invoke(null, new object[] { property })!;

    /// <summary>
    /// 将公开取值方法适配到统一记录入口
    /// </summary>
    /// <typeparam name="T">属性声明类型</typeparam>
    /// <typeparam name="V">属性值类型</typeparam>
    /// <param name="property">已验证的公开属性</param>
    /// <returns>读取单段属性的委托</returns>
    private static Func<object, object?> Read<T, V>(PropertyInfo property)
    {
        var get = (Func<T, V>)property.GetGetMethod()!.CreateDelegate(typeof(Func<T, V>));
        return target => get((T)target);
    }

    /// <summary>
    /// 只接收完成字段转换后的值
    /// </summary>
    /// <typeparam name="T">属性声明类型</typeparam>
    /// <typeparam name="V">属性值类型</typeparam>
    /// <param name="property">已验证的公开属性</param>
    /// <returns>写入单个属性的委托</returns>
    private static Action<object, object?> Write<T, V>(PropertyInfo property)
    {
        var set = (Action<T, V>)property.GetSetMethod()!.CreateDelegate(typeof(Action<T, V>));
        return (target, value) => set((T)target, (V)value!);
    }
    #endregion
}
