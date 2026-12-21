using WheelWizard.Shared.Binary;

namespace WheelWizard.WiiManagement.GameLicense;

// The save keeps friend entries and DWC tokens in separate arrays.
internal sealed class FriendRoster
{
    private const int LegacyCount = 30;
    public const int TokenSize = 0x0C;

    // First word of the DWC friend data: bits 11-12 hold the type, bit 13 is set once the friend added you back.
    private const uint DwcFriendTypeMask = 0x1800;
    public const uint DwcFriendTypeFriendKey = 0x1000;
    private const uint DwcFriendTypeProfileId = 0x1800;
    private const uint DwcFriendBuddyFlag = 0x2000;

    public byte[] Data { get; }
    public int Count { get; }
    public int EntrySize { get; }
    private readonly int _entries;
    private readonly int _tokens;

    private FriendRoster(byte[] data, int count, int entrySize, int entries, int tokens)
    {
        Data = data;
        Count = count;
        EntrySize = entrySize;
        _entries = entries;
        _tokens = tokens;
    }

    public static FriendRoster FromSave(byte[] save, int licenseOffset) =>
        new(save, LegacyCount, 0x1C0, licenseOffset + 0x56D0, licenseOffset + 0x8B50);

    public int EntryOffset(int index) => _entries + index * EntrySize;

    public int TokenOffset(int index) => _tokens + index * TokenSize;

    private uint TokenType(int index) => BigEndianBinary.BufferToUint32(Data, TokenOffset(index)) & DwcFriendTypeMask;

    public bool HasToken(int index) => TokenType(index) != 0;

    public uint TokenProfileId(int index) =>
        TokenType(index) is DwcFriendTypeFriendKey or DwcFriendTypeProfileId
            ? BigEndianBinary.BufferToUint32(Data, TokenOffset(index) + 4)
            : 0;

    public bool IsRegistered(int index) =>
        TokenType(index) == DwcFriendTypeProfileId
        && (BigEndianBinary.BufferToUint32(Data, TokenOffset(index)) & DwcFriendBuddyFlag) != 0
        && TokenProfileId(index) == BigEndianBinary.BufferToUint32(Data, EntryOffset(index) + 4);
}
