namespace WheelWizard.Test.Shared;

/// <summary>A test that needs Windows itself, such as its shell or its kind of paths.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Needs Windows";
    }
}

/// <summary>The same for a test with data.</summary>
public sealed class WindowsTheoryAttribute : TheoryAttribute
{
    public WindowsTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Needs Windows";
    }
}
