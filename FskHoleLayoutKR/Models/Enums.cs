namespace FskHoleLayoutKR.Models
{
    public enum ProcessingStatus
    {
        Success,
        AlreadyProcessed,
        HostNotFound,
        PlacementFailed,
        UndefinedHostType,
        InvalidParameters
    }

    public enum OpeningHostType
    {
        Undefined,
        Floor,
        Wall
    }
}
