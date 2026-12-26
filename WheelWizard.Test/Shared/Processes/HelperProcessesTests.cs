using System.Diagnostics;
using WheelWizard.Shared.Processes;

namespace WheelWizard.Test.Shared.Processes;

public class HelperProcessesTests
{
    [WindowsFact]
    public async Task TheyEndWithTheirGroup_AndWhatTheyStartedToo()
    {
        // As CMake does with Ninja: it starts another program and waits for it, here once it is told to
        using var helper = Process.Start(
            new ProcessStartInfo("cmd.exe", "/c \"set /p go= & ping -n 120 127.0.0.1\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            }
        )!;
        var group = new HelperProcesses();
        group.Add(helper);
        await helper.StandardInput.WriteLineAsync("now");
        var line = await helper.StandardOutput.ReadLineAsync();
        while (line is not null && !line.Contains("127.0.0.1"))
            line = await helper.StandardOutput.ReadLineAsync();
        Assert.NotNull(line);
        Assert.False(helper.HasExited);

        group.Dispose();

        // Both write into the same output, so it ends with the last one
        await helper.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
    }
}
