/// <summary>
/// Contract used by the base door to validate and notify queued robot agents.
/// </summary>
public interface IBaseDoorAgent
{
    bool CanUseBaseDoor { get; }
    void OnBaseDoorOpened(bool enteringBase);
}
