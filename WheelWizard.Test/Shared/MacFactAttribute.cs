namespace WheelWizard.Test.Shared;

/// <summary>A test that needs the tools of a real Mac; the CI's macOS job runs it.</summary>
public sealed class MacFactAttribute : FactAttribute
{
    public MacFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
            Skip = "Needs macOS";
    }
}

/// <summary>The same for a test with data.</summary>
public sealed class MacTheoryAttribute : TheoryAttribute
{
    public MacTheoryAttribute()
    {
        if (!OperatingSystem.IsMacOS())
            Skip = "Needs macOS";
    }
}
