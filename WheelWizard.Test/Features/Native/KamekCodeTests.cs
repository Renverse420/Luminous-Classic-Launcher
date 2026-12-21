using System.Buffers.Binary;
using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public class KamekCodeTests
{
    private const uint Blr = 0x4E800020;

    // One region's module: instructions first, then the constructor list, then data; entries as (id, address, argument), an address from 0x80000000 on is
    // one in the game.
    private static byte[] Module(uint[] code, uint codeEnd, (byte Id, uint Address, uint Argument)[] entries)
    {
        var words = new List<uint> { 0x4B616D65, 0x6B000003, 0, (uint)code.Length * 4, codeEnd, codeEnd, 0, 0 };
        words.AddRange(code);
        foreach (var (id, address, argument) in entries)
        {
            if (address >= 0x80000000)
                words.AddRange([((uint)id << 24) | 0xFFFFFE, address, argument]);
            else
                words.AddRange([((uint)id << 24) | address, argument]);
        }
        words[6] = (uint)words.Count * 4;
        return words.SelectMany(word => new[] { (byte)(word >> 24), (byte)(word >> 16), (byte)(word >> 8), (byte)word }).ToArray();
    }

    private static byte[] CodePul(params byte[][] regions)
    {
        var sizes = Enumerable.Range(0, 4).Select(i => i < regions.Length ? regions[i] : []).ToArray();
        var head = new byte[16];
        for (var i = 0; i < 4; i++)
            BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(i * 4), (uint)sizes[i].Length);
        return [.. head, .. sizes.SelectMany(size => size)];
    }

    // 0x00 bl 0x08 | 0x04 blr | 0x08 b 0x04 (a function that is one jump) | 0x0C a function only the code takes the address of
    // 0x10 a switch: cmplwi r3, 1 / addi r4, r4, table / bctr, its two places 0x1C and 0x20 | data: 0x24 a function pointer, 0x28 the switch's table
    private static readonly uint[] Code =
    [
        0x48000001,
        Blr,
        0x4BFFFFFC,
        0x38600001,
        0x28030001,
        0x38840000,
        0x4E800420,
        0x38600002,
        Blr,
        0,
        0,
        0,
    ];

    private static readonly (byte, uint, uint)[] Entries =
    [
        (6, 0x12, 0x28), // lis's half, before the first branch entry
        (10, 0x00, 0x08), // the call
        (4, 0x0E, 0x0C), // an address the code builds
        (4, 0x16, 0x28), // the switch's table
        (1, 0x24, 0x04), // a function table in the data
        (1, 0x28, 0x1C),
        (1, 0x2C, 0x20),
        (1, 0x808BFAF0, 0x08), // a function written into one of the game's tables
        (64, 0x80512345 & ~3u, 0x08),
        (1, 0x808BFAF4, 0x80001234), // the game's own code
    ];

    [Fact]
    public void EveryFunctionBehindAPointer_IsFound_AndSwitchPlacesAreNot()
    {
        var pul = CodePul(Module(Code, 0x24, Entries));
        Assert.Equal([0x04u, 0x08u, 0x0Cu], KamekCode.FunctionsBehindPointers(pul, 0));
        Assert.Empty(KamekCode.FunctionsBehindPointers(pul, 1));
    }

    [Fact]
    public void MarkedCode_HasOneMoreBranchEntryPerFunction_InFrontOfTheRealOne()
    {
        var module = Module(Code, 0x24, Entries);
        var marked = KamekCode.WithFunctionStarts(CodePul(module, module));

        // Entries before the first branch entry stay where they were, the new ones name the same instruction, the real one is the last to set it
        var expected = Module(Code, 0x24, [Entries[0], (10, 0x00, 0x04), (10, 0x00, 0x08), (10, 0x00, 0x0C), .. Entries[1..]]);
        Assert.Equal(CodePul(expected, expected), marked);
    }

    [Fact]
    public void MarkedCode_KeepsTheInstructionsAndData()
    {
        var marked = KamekCode.WithFunctionStarts(CodePul(Module(Code, 0x24, Entries)));
        Assert.Equal(Module(Code, 0x24, [])[0x20..], marked[0x30..(0x30 + Code.Length * 4)]);
    }

    [Fact]
    public void Patch_IsLeftOut_OfOneRegionOnly()
    {
        var module = Module(Code, 0x24, Entries);
        var pul = CodePul(module, module);

        var expected = Module(Code, 0x24, [.. Entries[..8], Entries[9]]);
        Assert.Equal(CodePul(module, expected), KamekCode.WithoutPatch(pul, 1, 0x80512344));
        // Also the last entry; and nothing changes where the module writes nothing, or for a region the pack doesn't have
        Assert.Equal(CodePul(Module(Code, 0x24, Entries[..9]), module), KamekCode.WithoutPatch(pul, 0, 0x808BFAF4));
        Assert.Equal(pul, KamekCode.WithoutPatch(pul, 0, 0x80512348));
        Assert.Equal(pul, KamekCode.WithoutPatch(pul, 3, 0x80512344));
    }

    [Fact]
    public void StoresIntoTheGamesInstructions_AreLeftOut()
    {
        uint[] code =
        [
            0x3C608017, // lis r3, 0x8017: the packs' Deflicker, as the compiler writes it
            0x8003FBA0, // lwz r0, -0x460(r3)
            0x7C00F840, // cmplw r0, r31
            0x41820008, // beq +8
            0x93E3FBA0, // stw r31, -0x460(r3): 8016FBA0
            0x3C80801A, // lis r4, 0x801A
            0x388486F4, // addi r4, r4, -0x790C
            0x94A4FFBC, // stwu r5, -0x44(r4): 801986B0
            0x3CC08000, // lis r6, 0x8000
            0x90065EFC, // stw r0, 0x5EFC(r6): not in the game's instructions
            0x3C608017, // lis r3, 0x8017
            0x48000001, // bl: r3 may be anything behind it
            0x93E3FBA0, // stw r31, -0x460(r3)
            0x3C608017, // lis r3, 0x8017
            0x93E3FBA0, // stw r31, -0x460(r3): another way leads here, with another r3
            0x4182FFFC, // beq -4
            Blr,
        ];
        var pul = CodePul(Module(code, (uint)code.Length * 4, []), Module(code, (uint)code.Length * 4, []));
        var expected = (uint[])code.Clone();
        expected[4] = 0x60000000; // nop
        expected[7] = 0x3884FFBC; // addi r4, r4, -0x44: the register still changes
        Assert.Equal(
            CodePul(Module(expected, (uint)code.Length * 4, []), Module(code, (uint)code.Length * 4, [])),
            KamekCode.WithoutWritesTo(pul, 0, [(0x800072C0, 0x80244DE0)])
        );
        Assert.Equal(pul, KamekCode.WithoutWritesTo(pul, 0, [(0x80300000, 0x80400000)]));
    }

    [Fact]
    public void GameInstructions_AreReadFromTheDiscsFiles()
    {
        var dol = new byte[0x100];
        void Put(byte[] file, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(offset), value);
        Put(dol, 0x48, 0x80004000); // the start-up code
        Put(dol, 0x90, 0x2460);
        Put(dol, 0x4C, 0x800072C0);
        Put(dol, 0x94, 0x23DB20);
        Put(dol, 0x64, 0x80006460); // data
        Put(dol, 0xAC, 0x5C0);
        var rel = new byte[0x100];
        Put(rel, 0x0C, 3);
        Put(rel, 0x10, 0x4C);
        Put(rel, 0x54, 0xF0 | 1); // section 1: instructions
        Put(rel, 0x58, 0x37F030);
        Put(rel, 0x5C, 0x37F120); // section 2: data
        Put(rel, 0x60, 0x1000);

        Assert.Equal([(0x800072C0u, 0x80244DE0u), (0x805102E0u + 0xF0, 0x8088F400u)], GameInstructions.Of(dol, rel, 0x805102E0));
    }

    [Fact]
    public void ModuleWithoutBranchEntries_StaysAsItIs()
    {
        var pul = CodePul(Module(Code, 0x24, [(1, 0x24, 0x04)]));
        Assert.Equal(pul, KamekCode.WithFunctionStarts(pul));
    }

    [Fact]
    public void DamagedFiles_AreRefused()
    {
        var pul = CodePul(Module(Code, 0x24, Entries));
        Assert.Throws<InvalidDataException>(() => KamekCode.WithFunctionStarts(pul[..^4]));
        Assert.Throws<InvalidDataException>(() => KamekCode.WithFunctionStarts(new byte[8]));
        Assert.Throws<InvalidDataException>(() => KamekCode.WithFunctionStarts(CodePul(Module(Code, 0x24, [(99, 0, 0)]))));
        pul[16] = 0;
        Assert.Throws<InvalidDataException>(() => KamekCode.WithFunctionStarts(pul));
    }
}
