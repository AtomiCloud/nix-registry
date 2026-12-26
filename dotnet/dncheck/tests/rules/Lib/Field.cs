namespace Lib.FieldCases;

public class HalfOwn
{
    public int Semi
    {
        get;
        set => field = value + 1; // UnusedMember.Global
    }

    public int SemiGetDead
    {
        get; // UnusedMember.Global
        set => field = value + 1;
    }
}
