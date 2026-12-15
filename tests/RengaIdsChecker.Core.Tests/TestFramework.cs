using System.Reflection;
using System.Runtime.CompilerServices;

namespace RengaIdsChecker.Core.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class RequiresFixturesAttribute(params string[] paths) : Attribute
{
    public string[] Paths { get; } = paths;
}

public sealed class AssertionException : Exception
{
    public AssertionException(string message)
        : base(message)
    {
    }
}

public static class Assert
{
    public static void True(bool condition, string? message = null, [CallerArgumentExpression(nameof(condition))] string? expr = null)
    {
        if (!condition)
        {
            throw new AssertionException(message ?? $"ожидалось true: {expr}");
        }
    }

    public static void False(bool condition, string? message = null, [CallerArgumentExpression(nameof(condition))] string? expr = null)
    {
        if (condition)
        {
            throw new AssertionException(message ?? $"ожидалось false: {expr}");
        }
    }

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new AssertionException((message is null ? string.Empty : message + ": ") + $"ожидалось «{expected}», получено «{actual}»");
        }
    }

    public static T NotNull<T>(T? value, string? message = null)
        where T : class
    {
        return value ?? throw new AssertionException(message ?? "ожидалось не null");
    }
}

/// <summary>Минимальный раннер: находит статические методы с [Test] и выполняет их.</summary>
public static class TestRunner
{
    public static int RunAll(string? filter)
    {
        var tests = typeof(TestRunner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<TestAttribute>() is not null)
            .Where(m => filter is null || (m.DeclaringType!.Name + "." + m.Name).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType!.Name).ThenBy(m => m.Name)
            .ToList();

        var failed = 0;
        var skipped = 0;
        foreach (var m in tests)
        {
            var name = m.DeclaringType!.Name + "." + m.Name;
            var required = m.GetCustomAttribute<RequiresFixturesAttribute>();
            if (required is not null && required.Paths.Any(path => !File.Exists(Paths.Fixture(path))))
            {
                skipped++;
                Console.WriteLine("  skip " + name + " (нет локальных тестовых данных)");
                continue;
            }

            try
            {
                m.Invoke(null, null);
                Console.WriteLine("  ok   " + name);
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                Console.WriteLine("  FAIL " + name + ": " + (ex.InnerException?.Message ?? ex.Message));
            }
        }

        Console.WriteLine($"Выполнено: {tests.Count - skipped}, пропущено: {skipped}, провалено: {failed}");
        return failed;
    }
}
