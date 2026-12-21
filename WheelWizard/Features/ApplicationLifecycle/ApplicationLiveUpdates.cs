using WheelWizard.RrRooms;

namespace WheelWizard.ApplicationLifecycle;

public interface IApplicationLiveUpdates
{
    void Start();
}

public sealed class ApplicationLiveUpdates(LiveRoomsService rooms, DirectRoomsService directRooms) : IApplicationLiveUpdates
{
    public void Start()
    {
        rooms.Start();
        directRooms.Start();
    }
}
