// TEST ONLY: the launcher's own change (DiscordThread) on a discord_presence.cpp: apply <in> <out>
using WheelWizard.Native;

File.WriteAllText(args[1], DiscordThread.OfItsOwn(File.ReadAllText(args[0])));
Console.WriteLine($"changed: {new FileInfo(args[0]).Length} -> {new FileInfo(args[1]).Length} bytes");
