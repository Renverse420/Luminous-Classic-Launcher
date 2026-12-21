using Refit;

namespace WheelWizard.RrRooms;

/// <summary>Retro WFC's public room list, the one part of its API this launcher uses.</summary>
public interface IRwfcApi
{
    [Get("/api/roomstatus")]
    Task<RwfcRoomStatusResponse> GetRoomStatusAsync();
}
