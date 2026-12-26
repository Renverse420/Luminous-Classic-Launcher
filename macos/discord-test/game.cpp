// TEST ONLY: makes the calls that the game makes to WiiCompiled's Discord part and measures how long each keeps the caller: game <loading screens> <milliseconds between them> <end: return | exit | throw>
#include "discord_presence.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <thread>
static double most = 0, all = 0;
template <class F> static void Call(const char* name, F f) {
    const auto a = std::chrono::steady_clock::now(); f();
    const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - a).count();
    all += ms; if (ms > most) most = ms;
    if (ms > 20) { std::printf("  %s kept the game for %.0f ms\n", name, ms); std::fflush(stdout); }
}
int main(int argc, char** argv) {
    const int screens = argc > 1 ? std::atoi(argv[1]) : 6, between = argc > 2 ? std::atoi(argv[2]) : 700; const char* end = argc > 3 ? argv[3] : "return";
    using namespace DiscordPresence; const auto sleep = [](int ms) { std::this_thread::sleep_for(std::chrono::milliseconds(ms)); };
    Call("the start", [] { Initialize("1364634913982120077", "Mario Kart Wii"); }); sleep(300);
    Call("the pack's client", [] { SetClient("1364634913982120078"); });
    for (int i = 1; i <= screens; ++i) {
        Call("a loading screen", [i] { Activity a; a.details = "Screen " + std::to_string(i); a.state = "a \"quoted\" \xE3\x83\x9E\xE3\x83\xAA\xE3\x82\xAA"; a.largeImageKey = "logo"; a.partySize = i; a.partyMax = 12; SetActivity(a); });
        if (i == 2) Call("an invite", [] { JoinInfo j; j.partyId = "room"; j.secret = "secret"; SetJoin(j); });
        Call("a question for invites", [] { if (const auto s = TakeJoinSecret(0); !s.empty()) std::printf("  invite: %s\n", s.c_str()); });
        sleep(between);
    }
    Call("the end", [] { Shutdown(); });
    std::printf("longest %.1f ms, together %.1f ms\n", most, all); std::fflush(stdout);
    if (!std::strcmp(end, "exit")) std::exit(0);
    return 0;
}
