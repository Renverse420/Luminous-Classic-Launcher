using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public class DiscordThreadTests
{
    // The end of WiiCompiled's discord_presence.cpp, where the game's thread comes in, and the include that the change goes next to
    internal const string Source = """
        #include <mutex>
        #include <optional>

        namespace DiscordPresence {
        namespace {

        class Client {
        public:
            void SetActivity(Activity activity) {
                SendActivityLocked();
            }
        };

        Client g_client;

        } // namespace

        void Initialize(const std::string& basicClientId, const std::string& basicTitle) {
            g_client.Initialize(basicClientId, basicTitle);
        }

        void SetClient(const std::string& clientId) {
            g_client.SetClient(clientId);
        }

        void SetActivity(Activity activity) {
            g_client.SetActivity(std::move(activity));
        }

        void SetJoin(JoinInfo join) {
            g_client.SetJoin(std::move(join));
        }

        std::string TakeJoinSecret(uint32_t waitMilliseconds) {
            return g_client.TakeJoinSecret(waitMilliseconds);
        }

        void Reset() {
            g_client.Reset();
        }

        void Shutdown() {
            g_client.Shutdown();
        }

        } // namespace DiscordPresence

        """;

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void TheGame_OnlyLeavesItsCalls_AndNeverTalksToDiscordItself(string lineEnd)
    {
        var changed = DiscordThread.OfItsOwn(Source.ReplaceLineEndings(lineEnd));

        // Everything behind the anonymous namespace is what the game calls
        var called = changed[changed.IndexOf("} // namespace\n", StringComparison.Ordinal)..].Split('\n');
        Assert.DoesNotContain(called, line => line.TrimStart().StartsWith("g_client.") || line.Contains("return g_client."));
        Assert.Equal(5, called.Count(line => line.StartsWith("    g_thread.Leave(CallKind::k")));
        Assert.Single(called, "    return g_thread.TakeJoinSecret();");
        // Only a newer status may take the place of one that still waits; what the client is told step by step has to come in full
        Assert.Single(called, line => line.Contains("CallKind::kStatus") && line.Contains("g_client.SetActivity(activity)"));
        // The way Discord is talked to stays WiiCompiled's
        Assert.Contains("        SendActivityLocked();\n", changed);
        Assert.DoesNotContain("\r", changed);
    }

    [Theory]
    [InlineData("Client g_client;")]
    [InlineData("    g_client.SetActivity(std::move(activity));")]
    [InlineData("    g_client.Shutdown();")]
    [InlineData("#include <mutex>")]
    public void AnotherWiiCompiled_StopsTheBuild_InsteadOfBeingHalfChanged(string place)
    {
        Assert.Throws<InvalidDataException>(() => DiscordThread.OfItsOwn(Source.ReplaceLineEndings("\n").Replace(place + "\n", "\n")));
        Assert.Throws<InvalidDataException>(() => DiscordThread.OfItsOwn(Source + place + "\n"));
    }

    [Fact]
    public void Workspace_IsChangedOnce_AndNotCompiledAgainAfterwards()
    {
        var workspace = Directory.CreateTempSubdirectory("discord-thread-").FullName;
        try
        {
            var file = Path.Combine(workspace, "runtime", "src", "discord_presence.cpp");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Source);
            DiscordThread.Use(workspace);
            Assert.Equal(Source, File.ReadAllText(file + ".original"));
            var changed = File.ReadAllText(file);
            Assert.Equal(DiscordThread.OfItsOwn(Source), changed);

            var before = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(file, before);
            DiscordThread.Use(workspace);
            Assert.Equal(changed, File.ReadAllText(file));
            Assert.Equal(before, File.GetLastWriteTimeUtc(file));
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }
}
