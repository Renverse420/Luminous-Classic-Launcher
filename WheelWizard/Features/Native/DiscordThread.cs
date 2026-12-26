namespace WheelWizard.Native;

/// <summary>
/// A thread of its own for Discord. The packs tell Discord what the player is doing at every loading screen, and WiiCompiled passes that on right
/// there, on the game's own thread: without a connection it makes one and waits up to a second for Discord's greeting. When Discord didn't answer,
/// the whole game stood still for that second, at its start and at one loading screen after the other. With this change the game only leaves its
/// message and goes on; that thread does all the talking and all the waiting, in the game's order.
/// </summary>
public static class DiscordThread
{
    /// <summary>
    /// Every place of WiiCompiled's <c>discord_presence.cpp</c> where the game's thread came to Discord, and what is there instead. Its
    /// <c>Client</c>, which knows how to talk to Discord, stays as it is.
    /// </summary>
    private static readonly IReadOnlyList<(string Before, string After)> Changes =
    [
        (
            "#include <mutex>\n",
            "#include <condition_variable>\n#include <deque>\n#include <exception>\n#include <functional>\n#include <mutex>\n"
        ),
        ("Client g_client;\n", Client),
        (
            "    g_client.Initialize(basicClientId, basicTitle);\n",
            "    g_thread.Leave(CallKind::kStep, [basicClientId, basicTitle] { g_client.Initialize(basicClientId, basicTitle); });\n"
        ),
        ("    g_client.SetClient(clientId);\n", "    g_thread.Leave(CallKind::kStep, [clientId] { g_client.SetClient(clientId); });\n"),
        (
            "    g_client.SetActivity(std::move(activity));\n",
            "    g_thread.Leave(CallKind::kStatus, [activity = std::move(activity)] { g_client.SetActivity(activity); });\n"
        ),
        (
            "    g_client.SetJoin(std::move(join));\n",
            "    g_thread.Leave(CallKind::kStep, [join = std::move(join)] { g_client.SetJoin(join); });\n"
        ),
        (
            "    return g_client.TakeJoinSecret(waitMilliseconds);\n",
            "    (void)waitMilliseconds; // nothing here waits: an invite is there the next time the game asks\n    return g_thread.TakeJoinSecret();\n"
        ),
        ("    g_client.Reset();\n", "    g_thread.Leave(CallKind::kStep, [] { g_client.Reset(); });\n"),
        ("    g_client.Shutdown();\n", "    // Discord sees the program end by itself: the end doesn't wait for it either\n"),
    ];

    private const string Client = """
        // Luminous & Classic Launcher (DiscordThread.cs): the game only leaves its calls here and goes on. A thread of its own makes them, in the
        // same order, and does all the waiting for Discord. Neither is ever destroyed, as that thread can still be waiting when the program ends.
        Client& g_client = *new Client;

        enum class CallKind { kStep, kStatus, kQuestion };

        class DiscordThread {
        public:
            void Leave(CallKind kind, std::function<void()> call) {
                std::lock_guard<std::mutex> lock(mutex_);
                // Of statuses in a row that are still waiting here only the newest one matters (of questions too)
                if (kind != CallKind::kStep && !calls_.empty() && calls_.back().first == kind) {
                    calls_.back().second = std::move(call);
                    return;
                }
                calls_.emplace_back(kind, std::move(call));
                if (!started_) {
                    started_ = true;
                    try {
                        std::thread([this] { Run(); }).detach();
                    } catch (const std::exception&) {
                        // Without a thread there is no status, but a game
                    }
                }
                arrived_.notify_one();
            }

            std::string TakeJoinSecret() {
                Leave(CallKind::kQuestion, [this] {
                    std::string secret = g_client.TakeJoinSecret(0);
                    if (!secret.empty()) {
                        std::lock_guard<std::mutex> lock(mutex_);
                        secret_ = std::move(secret);
                    }
                });
                std::lock_guard<std::mutex> lock(mutex_);
                return std::exchange(secret_, std::string{});
            }

        private:
            void Run() {
                std::unique_lock<std::mutex> lock(mutex_);
                for (;;) {
                    arrived_.wait(lock, [this] { return !calls_.empty(); });
                    const std::function<void()> call = std::move(calls_.front().second);
                    calls_.pop_front();
                    lock.unlock();
                    try {
                        call();
                    } catch (const std::exception&) {
                        // Discord is never worth the end of a game
                    }
                    lock.lock();
                }
            }

            std::mutex mutex_;
            std::condition_variable arrived_;
            std::deque<std::pair<CallKind, std::function<void()>>> calls_;
            std::string secret_;
            bool started_ = false;
        };

        DiscordThread& g_thread = *new DiscordThread;

        """;

    /// <summary>Changes the workspace's runtime.</summary>
    public static void Use(string workspace)
    {
        var file = Path.Combine(workspace, "runtime", "src", "discord_presence.cpp");
        var original = file + ".original";
        if (!File.Exists(original))
            File.Copy(file, original);
        var text = OfItsOwn(File.ReadAllText(original));
        // An unchanged file keeps its time, so nothing is compiled again for it
        if (File.ReadAllText(file) != text)
            File.WriteAllText(file, text);
    }

    public static string OfItsOwn(string source)
    {
        source = source.ReplaceLineEndings("\n");
        if (Changes.Any(change => source.Split(change.Before).Length != 2))
            throw new InvalidDataException("WiiCompiled's Discord code isn't what it was.");
        return Changes.Aggregate(source, (text, change) => text.Replace(change.Before, change.After.ReplaceLineEndings("\n")));
    }
}
