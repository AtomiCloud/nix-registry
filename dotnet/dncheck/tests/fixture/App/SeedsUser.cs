using Lib.Seeds;

namespace App;

internal static class SeedsUser
{
    public static int Use()
    {
        var m = new S04Members(1, 2) { S04NeverRead = 3 };
        m.S04ReturnIgnored();
        m.S04Raise();
        IS05 five = new S05Impl();
        S06Base six = new S06Derived();
        var locals = new S10Locals();
        locals.CallPrivate();
        return S03NeverInstantiated.Touch() + m.S04Used() + S04Members.S04Generic<int, string>(1)
            + five.S05Used() + new S05Impl().S05NeverViaInterface() + six.S06Used() + new S07Positional(1, 2).Read + (int)S08Enum.Used + 1.S09Used()
            + locals.Run(1) + new S11Generic<int>().Value() + S12Constants.Used + new S14Nested().Go() + new S15Primary(1, 2).Get();
    }
}
