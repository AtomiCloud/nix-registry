using Lib.ConstructorsCases;

namespace App;

internal static class UseConstructors
{
    public static void Run()
    {
        Console.WriteLine(Make.One<Constraint>());
        Console.WriteLine(new Constraint("a").Name);
        Console.WriteLine(new Factory<GenericClass>().Give());
        Console.WriteLine(new GenericClass("a").Name);
        Console.WriteLine(Activator.CreateInstance<Activated>());
        Console.WriteLine(new Activated("a").Name);
        Console.WriteLine(Activator.CreateInstance(typeof(ActivatedByType))!);
        Console.WriteLine(new ActivatedByType("a").Name);
        Console.WriteLine(Activator.CreateInstance(typeof(ActivatedWithValue), 1)!);
        Console.WriteLine(new ActivatedWithValue("a").Name);
        Console.WriteLine(new Rows<Marked>().Count);
        Console.WriteLine(new Marked("a").Name);
        Console.WriteLine(System.Text.Json.JsonSerializer.Deserialize<FromJson>("{}")!);
        Console.WriteLine(new FromJson("a").Name);
        Console.WriteLine(new List<Listed>().Count);
        Console.WriteLine(new Listed("a").Name);
        Console.WriteLine(typeof(Asked).Name);
        Console.WriteLine(new Asked("a").Name);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new ToJson("b")));
        Console.WriteLine(new ToJson("a").Name);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new ToJsonByType("b"), typeof(ToJsonByType)));
        Console.WriteLine(new ToJsonByType("a").Name);
        Console.WriteLine(1);
        Console.WriteLine(new Nobody("a").Name);
        Console.WriteLine(Make.One<Below>().Name + new Below("a").Name + Make.One<OnlyMade>().Name);
    }
}
