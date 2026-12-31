using System.IO.Abstractions;
using System.Reflection;

namespace WheelWizard.Test.Shared.IO;

/// <summary>
/// The made-up file system swaps two files in one step. A real one needs two, and something can go wrong in between: a Mac makes the backup first and then gives the new file the name. On Windows
/// the old file becomes the backup first, so for a moment none of them has the name.
/// </summary>
/// <remarks>.NET can't pass on methods with a span ("invalid program"): <c>WriteAllBytes</c> needs an array here.</remarks>
public class TwoStepSwaps : DispatchProxy
{
    private object _files = null!;
    private Action<string, string> _between = null!;

    /// <param name="between">Gets the paths of the file and of its backup before each swap. When it throws, the swap isn't done.</param>
    public static T Of<T>(T files, Action<string, string> between)
        where T : class
    {
        var proxy = Create<T, TwoStepSwaps>();
        ((TwoStepSwaps)(object)proxy)._files = files;
        ((TwoStepSwaps)(object)proxy)._between = between;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IFile.Replace))
            _between((string)args![1]!, (string)args[2]!);
        var result = method.Invoke(_files, BindingFlags.DoNotWrapExceptions, null, args, null);
        return result is IFile file ? Of(file, _between) : result;
    }
}
