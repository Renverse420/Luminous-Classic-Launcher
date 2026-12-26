using System.Runtime.InteropServices;

namespace WheelWizard.Shared.Platform;

/// <summary>A graphics card as Windows names it, e.g. <c>NVIDIA GeForce RTX 4070</c>.</summary>
/// <param name="Vendor">The maker's PCI number: 0x10DE is NVIDIA.</param>
public sealed record GraphicsCard(string Name, uint Vendor);

public interface IGraphicsCards
{
    /// <summary>
    /// This computer's graphics cards as they are right now: many laptops switch their second one off to save power, and on again. Only known on
    /// Windows; empty elsewhere.
    /// </summary>
    IReadOnlyList<GraphicsCard> All { get; }
}

public sealed unsafe class GraphicsCards : IGraphicsCards
{
    public IReadOnlyList<GraphicsCard> All => OperatingSystem.IsWindows() ? Read() : [];

    /// <summary>
    /// Asks DXGI, the part of Windows that games ask too. Its objects are called through their tables of functions: the numbers below are the
    /// places in the tables of <c>IDXGIFactory1</c> and <c>IDXGIAdapter1</c>, which never change.
    /// </summary>
    private static List<GraphicsCard> Read()
    {
        const int release = 2,
            enumAdapters1 = 12,
            getDesc1 = 10;
        var cards = new List<GraphicsCard>();
        var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        void*** factory;
        if (CreateDXGIFactory1(&factoryId, &factory) < 0)
            return cards;
        void*** adapter;
        for (var i = 0u; ((delegate* unmanaged<void***, uint, void****, int>)(*factory)[enumAdapters1])(factory, i, &adapter) >= 0; i++)
        {
            Description description;
            if (((delegate* unmanaged<void***, Description*, int>)(*adapter)[getDesc1])(adapter, &description) >= 0)
                cards.Add(new(new string(description.Name), description.Vendor));
            _ = ((delegate* unmanaged<void***, uint>)(*adapter)[release])(adapter);
        }
        _ = ((delegate* unmanaged<void***, uint>)(*factory)[release])(factory);
        return cards;
    }

    /// <summary><c>DXGI_ADAPTER_DESC1</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Description
    {
        public fixed char Name[128];
        public uint Vendor;
        public uint Device;
        public uint SubSystem;
        public uint Revision;
        public nuint VideoMemory;
        public nuint SystemMemory;
        public nuint SharedMemory;
        public uint IdLow;
        public int IdHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(Guid* id, void**** factory);
}
