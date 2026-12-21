using System.Buffers.Binary;

namespace WheelWizard.Native;

/// <summary>
/// The pack's code file (<c>CodeR.pul</c>: four Kamek modules, one per region, behind a table of their sizes), prepared for
/// WiiCompiled's translator.
/// <para>
/// The translator has to know where every function starts, as a call through a pointer to anything else ends the program
/// ("tried to execute guest address ..., but that function was not translated"). It takes the target of every branch entry
/// (Rel24) of the module as one, but only guesses for pointers: from how the first instructions look, and not at all for
/// pointers the module writes into the game. In both packs it misses two functions, one of them in the main menu.
/// </para>
/// <para>
/// No guess is needed: whatever the game can reach through a pointer has a relocation entry with its address. So each of
/// those functions gets a Rel24 entry of its own here, all for the instruction of the first real Rel24 entry and right in
/// front of it: the real one comes last and sets the instruction's whole target, so the module's code comes out unchanged.
/// </para>
/// <para>
/// A native program also ends at any write into the game's instructions, as those were translated beforehand. The packs do that for their
/// Deflicker setting, at every race: such a store is taken out of the copy (<see cref="WithoutWritesTo"/>), and the setting does nothing.
/// </para>
/// </summary>
public static class KamekCode
{
    private const int HeaderSize = 0x20;
    private const uint Bctr = 0x4E800420;
    private const uint Blr = 0x4E800020;
    private const uint Nop = 0x60000000;

    /// <summary>How far before a store the instruction that sets its address is looked for.</summary>
    private const int StoreLookBack = 32;

    /// <summary>How far before a switch's <c>bctr</c> its table's address and bounds check are looked for, in instructions.</summary>
    private const int SwitchLookBack = 24;

    private enum Command : byte
    {
        Addr32 = 1,
        Addr16Lo = 4,
        Addr16Hi = 5,
        Addr16Ha = 6,
        Rel24 = 10,
        Write32 = 32,
        Write16 = 33,
        Write8 = 34,
        CondWritePointer = 35,
        CondWrite32 = 36,
        CondWrite16 = 37,
        CondWrite8 = 38,
        Branch = 64,
        BranchLink = 65,
    }

    /// <param name="Offset">Where the entry starts in its module.</param>
    /// <param name="Address">An offset into the module's code, or a game address when <paramref name="InGame"/>.</param>
    private readonly record struct Entry(int Offset, Command Id, bool InGame, uint Address, uint Argument);

    /// <summary>The same code file with an entry for every function that is reached through a pointer.</summary>
    public static byte[] WithFunctionStarts(byte[] codePul)
    {
        return JoinRegions(SplitRegions(codePul).Select(MarkModule).ToList());
    }

    /// <summary>The same code file without what a region's module (0 to 3: PAL, NTSC-U, NTSC-J, NTSC-K) writes at one place of the game.</summary>
    public static byte[] WithoutPatch(byte[] codePul, int region, uint gameAddress)
    {
        var modules = SplitRegions(codePul);
        var module = modules[region];
        if (module.Length == 0)
            return codePul;
        var entries = ReadEntries(module);
        var kept = new List<byte>(module[..entries.FirstOrDefault(new Entry(module.Length, 0, false, 0, 0)).Offset]);
        for (var i = 0; i < entries.Count; i++)
        {
            var end = i + 1 < entries.Count ? entries[i + 1].Offset : module.Length;
            if (!entries[i].InGame || entries[i].Address != gameAddress)
                kept.AddRange(module[entries[i].Offset..end]);
        }
        modules[region] = WithLength([.. kept]);
        return JoinRegions(modules);
    }

    /// <summary>
    /// The same code file whose region's module (0 to 3: PAL, NTSC-U, NTSC-J, NTSC-K) no longer stores anything in the given parts of the
    /// game, its instructions: those stores, whose address is a fixed one, become <c>nop</c>s (what an updating one does to its register stays).
    /// </summary>
    public static byte[] WithoutWritesTo(byte[] codePul, int region, IReadOnlyCollection<(uint Start, uint End)> gameInstructions)
    {
        var modules = SplitRegions(codePul);
        var module = modules[region];
        if (module.Length == 0)
            return codePul;
        var codeEnd = Word(module, 0x10);
        var joins = BranchTargets(module, codeEnd);
        for (uint place = 0; place + 4 <= codeEnd; place += 4)
        {
            if (
                StoreAddress(module, place, joins) is not { } address
                || !gameInstructions.Any(part => address >= part.Start && address < part.End)
            )
                continue;
            var store = Word(module, HeaderSize + (int)place);
            var register = (store >> 16) & 31;
            var updates = store >> 26 is 37 or 39 or 45;
            BinaryPrimitives.WriteUInt32BigEndian(
                module.AsSpan(HeaderSize + (int)place),
                updates ? (14u << 26) | (register << 21) | (register << 16) | (store & 0xFFFF) : Nop // addi
            );
        }
        return JoinRegions(modules);
    }

    /// <summary>The functions of a region's module (0 to 3: PAL, NTSC-U, NTSC-J, NTSC-K) that a pointer leads to, as offsets into its code.</summary>
    public static IReadOnlyCollection<uint> FunctionsBehindPointers(byte[] codePul, int region)
    {
        var module = SplitRegions(codePul)[region];
        return module.Length == 0 ? [] : FindFunctionsBehindPointers(module, ReadEntries(module));
    }

    private static List<byte[]> SplitRegions(byte[] codePul)
    {
        if (codePul.Length < 16)
            throw new InvalidDataException("The pack's CodeR.pul is too short.");
        var modules = new List<byte[]>();
        long at = 16;
        for (var region = 0; region < 4; region++)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(codePul.AsSpan(region * 4));
            if (at + size > codePul.Length)
                throw new InvalidDataException("The pack's CodeR.pul is cut off.");
            modules.Add(codePul.AsSpan((int)at, (int)size).ToArray());
            at += size;
        }
        if (at != codePul.Length)
            throw new InvalidDataException("The pack's CodeR.pul isn't the four regions' code.");
        return modules;
    }

    private static byte[] JoinRegions(List<byte[]> modules)
    {
        var result = new byte[16 + modules.Sum(module => module.Length)];
        var at = 16;
        for (var region = 0; region < 4; region++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(region * 4), (uint)modules[region].Length);
            modules[region].CopyTo(result, at);
            at += modules[region].Length;
        }
        return result;
    }

    /// <summary>Puts a changed module's length into its header (zero in Kamek 2 files, which only have the table's).</summary>
    private static byte[] WithLength(byte[] module)
    {
        if (Word(module, 0x18) != 0)
            BinaryPrimitives.WriteUInt32BigEndian(module.AsSpan(0x18), (uint)module.Length);
        return module;
    }

    private static byte[] MarkModule(byte[] module)
    {
        if (module.Length == 0)
            return module;
        var entries = ReadEntries(module);
        var branch = entries.FirstOrDefault(entry => entry is { Id: Command.Rel24, InGame: false });
        if (branch.Id != Command.Rel24)
            return module;
        var functions = FindFunctionsBehindPointers(module, entries);
        var result = new byte[module.Length + functions.Count * 8];
        module.AsSpan(0, branch.Offset).CopyTo(result);
        var at = branch.Offset;
        foreach (var function in functions)
        {
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(at), ((uint)Command.Rel24 << 24) | branch.Address);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(at + 4), function);
            at += 8;
        }
        module.AsSpan(branch.Offset).CopyTo(result.AsSpan(at));
        return WithLength(result);
    }

    private static List<Entry> ReadEntries(byte[] module)
    {
        if (module.Length < HeaderSize || !module.AsSpan(0, 5).SequenceEqual("Kamek"u8) || Word(module, 0x0C) > module.Length - HeaderSize)
            throw new InvalidDataException("The pack's CodeR.pul holds no Kamek module where one should be.");
        var entries = new List<Entry>();
        var at = HeaderSize + (int)Word(module, 0x0C);
        while (at < module.Length)
        {
            var start = at;
            var head = Next();
            var id = (Command)(head >> 24);
            if (!Enum.IsDefined(id))
                throw new InvalidDataException($"The pack's CodeR.pul has an entry of an unknown kind ({head >> 24}).");
            var address = head & 0xFFFFFF;
            var inGame = address == 0xFFFFFE;
            if (inGame)
                address = Next();
            var argument = Next();
            if (id is Command.CondWritePointer or Command.CondWrite32 or Command.CondWrite16 or Command.CondWrite8)
                Next();
            entries.Add(new(start, id, inGame, address, argument));
        }
        return entries;

        uint Next()
        {
            if (at + 4 > module.Length)
                throw new InvalidDataException("The pack's CodeR.pul ends in the middle of an entry.");
            at += 4;
            return Word(module, at - 4);
        }
    }

    /// <summary>
    /// Every place in the module's instructions whose address is put somewhere: into the module's data (function tables), into
    /// the game's, or by the code itself. The jump tables of <c>switch</c> statements hold places inside a function instead, so
    /// their entries are left out.
    /// </summary>
    private static SortedSet<uint> FindFunctionsBehindPointers(byte[] module, List<Entry> entries)
    {
        // Kamek puts the instructions first; the list of static constructors begins right behind them
        var codeEnd = Word(module, 0x10);
        var inData = new Dictionary<uint, uint>();
        var byCode = new Dictionary<uint, uint>();
        var functions = new SortedSet<uint>();
        foreach (var entry in entries)
        {
            if (entry.Argument >= 0x80000000)
                continue; // an address in the game
            if (entry.Id is Command.Addr32 or Command.CondWritePointer && entry.Argument < codeEnd)
            {
                if (entry.InGame)
                    functions.Add(entry.Argument);
                else
                    inData[entry.Address] = entry.Argument;
            }
            else if (entry is { Id: Command.Addr16Lo, InGame: false })
                byCode[entry.Address & ~3u] = entry.Argument;
        }

        var switchEntries = FindSwitchEntries(module, codeEnd, inData, byCode);
        functions.UnionWith(inData.Where(pointer => !switchEntries.Contains(pointer.Key)).Select(pointer => pointer.Value));
        functions.UnionWith(byCode.Values.Where(target => target < codeEnd));
        return functions;
    }

    /// <summary>Where the jump tables' entries are: a <c>bctr</c> with a table's address, and its bounds check, shortly before it.</summary>
    private static HashSet<uint> FindSwitchEntries(
        byte[] module,
        uint codeEnd,
        Dictionary<uint, uint> inData,
        Dictionary<uint, uint> byCode
    )
    {
        var switchEntries = new HashSet<uint>();
        for (uint jump = 0; jump + 4 <= codeEnd; jump += 4)
        {
            if (Instruction(jump) != Bctr)
                continue;
            uint? table = null;
            uint? count = null;
            for (var i = 1u; i <= SwitchLookBack && i * 4 <= jump && (table is null || count is null); i++)
            {
                var place = jump - i * 4;
                var instruction = Instruction(place);
                if (instruction is Blr or Bctr)
                    break;
                if (table is null && byCode.TryGetValue(place, out var target) && target >= codeEnd && inData.ContainsKey(target))
                    table = target;
                if (count is null && instruction >> 26 == 10) // cmplwi: the highest case
                    count = (instruction & 0xFFFF) + 1;
            }
            if (table is not { } start)
                continue;
            for (var i = 0u; (count is null || i < count) && inData.ContainsKey(start + i * 4); i++)
                switchEntries.Add(start + i * 4);
        }
        return switchEntries;

        uint Instruction(uint offset) => Word(module, HeaderSize + (int)offset);
    }

    /// <summary>The places a branch inside the module's code leads to (calls aside).</summary>
    private static HashSet<uint> BranchTargets(byte[] module, uint codeEnd)
    {
        var targets = new HashSet<uint>();
        for (uint place = 0; place + 4 <= codeEnd; place += 4)
        {
            var instruction = Word(module, HeaderSize + (int)place);
            if ((instruction & 3) != 0) // a call, or an absolute address
                continue;
            if (instruction >> 26 == 18) // b
                targets.Add(place + (uint)((int)(instruction << 6) >> 6));
            else if (instruction >> 26 == 16) // bc
                targets.Add(place + (uint)(short)instruction);
        }
        return targets;
    }

    /// <summary>
    /// Where the instruction stores to, if it is a store to a fixed address: its register is set by a <c>lis</c> (and <c>addi</c>) before
    /// it, with no other way into the code between them and nothing in between that could change the register. Null for everything else.
    /// </summary>
    private static uint? StoreAddress(byte[] module, uint place, HashSet<uint> joins)
    {
        var store = Word(module, HeaderSize + (int)place);
        if (store >> 26 is not (36 or 37 or 38 or 39 or 44 or 45)) // stw, stb, sth and their updating forms
            return null;
        var register = (store >> 16) & 31;
        if (register == 0)
            return null;
        var offset = (uint)(short)store;
        for (var i = 1u; i <= StoreLookBack && i * 4 <= place && !joins.Contains(place - (i - 1) * 4); i++)
        {
            var instruction = Word(module, HeaderSize + (int)(place - i * 4));
            var operation = instruction >> 26;
            var target = (instruction >> 21) & 31;
            var source = (instruction >> 16) & 31;
            if (operation is 14 or 15 && target == register)
            {
                offset += operation == 14 ? (uint)(short)instruction : instruction << 16;
                if (source == 0) // lis, li
                    return offset;
                register = source;
            }
            else if (MayChange(operation, instruction, target, source, register))
                return null;
        }
        return null;
    }

    /// <summary>Whether the register could be another one behind this instruction, or the instruction isn't followed by the next one.</summary>
    private static bool MayChange(uint operation, uint instruction, uint target, uint source, uint register) =>
        operation switch
        {
            10 or 11 => false, // cmplwi, cmpwi
            7 or 8 or 12 or 13 or 14 or 15 => target == register, // arithmetic with a number
            16 => (instruction & 1) != 0 && register is 0 or (>= 3 and <= 12), // bc; a call may change these registers
            18 => (instruction & 1) == 0 || register is 0 or (>= 3 and <= 12), // b, bl
            >= 20 and <= 29 => source == register, // rlwinm, ori and the like
            32 or 34 or 40 or 42 => target == register, // lwz, lbz, lhz, lha
            46 => target <= register, // lmw
            36 or 38 or 44 or 47 or 48 or 50 or 52 or 54 => false, // the stores, stmw, and the plain loads and stores of floats
            59 or 63 => false, // floats
            _ => target == register || source == register || operation is not (31 or (>= 33 and <= 55)),
        };

    private static uint Word(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
}

/// <summary>The parts of the game that are instructions.</summary>
public static class GameInstructions
{
    private const uint DolStart = 0x80004000;

    /// <summary>
    /// <c>main.dol</c>'s, without its first section (the start-up code from 80004000 on, where the packs keep a value of their own), and
    /// <c>StaticR.rel</c>'s at the address the game loads it to.
    /// </summary>
    public static List<(uint Start, uint End)> Of(byte[] mainDol, byte[] staticR, uint staticRAddress)
    {
        var parts = new List<(uint, uint)>();
        for (var i = 0; i < 7; i++)
        {
            var start = Word(mainDol, 0x48 + i * 4);
            var size = Word(mainDol, 0x90 + i * 4);
            if (size != 0 && start != DolStart)
                parts.Add((start, start + size));
        }
        var sections = (int)Word(staticR, 0x10);
        for (var i = 0; i < Word(staticR, 0x0C); i++)
        {
            var offset = Word(staticR, sections + i * 8);
            var size = Word(staticR, sections + i * 8 + 4);
            if ((offset & 1) != 0 && size != 0) // the mark of a section of instructions
                parts.Add((staticRAddress + (offset & ~1u), staticRAddress + (offset & ~1u) + size));
        }
        return parts;
    }

    private static uint Word(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
}
