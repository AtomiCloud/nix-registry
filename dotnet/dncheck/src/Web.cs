using Microsoft.CodeAnalysis;

namespace DnCheck;

/// <summary>
/// What ASP.NET Core finds by itself, by the conventions of its own code: which classes it creates, which of their methods it calls and which properties it sets.
/// A member that no convention names is checked like any other.
/// </summary>
/// <param name="hasMvc">MVC goes by the name alone, but only where there is MVC.</param>
internal sealed class Web(bool hasMvc)
{
    private const string Namespace = "Microsoft.AspNetCore";

    private static readonly string[] Verbs = ["Get", "Post", "Put", "Delete", "Patch", "Head", "Options"];

    public static Web In(Compilation compilation) => new(compilation.GetTypeByMetadataName(Namespace + ".Mvc.ControllerAttribute") is not null);

    public enum Part
    {
        None,
        Controller,
        Page,
        ViewComponent,
        TagHelper,

        /// <summary>A Blazor component with a route of its own. Any other is named by whoever shows it.</summary>
        Component,
    }

    public Part Of(INamedTypeSymbol type)
    {
        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, IsGenericType: false }) return Part.None;
        if (type.AllInterfaces.Any(i => Is(i, "IComponent"))) return type.GetAttributes().Any(a => Is(a.AttributeClass, "RouteAttribute")) ? Part.Component : Part.None;
        if (type.DeclaredAccessibility != Accessibility.Public || type.ContainingType is not null) return Part.None;
        if (type.AllInterfaces.Any(i => Is(i, "ITagHelper"))) return Part.TagHelper;
        if (HasOrInherits(type, "PageModelAttribute")) return Part.Page;
        if (((hasMvc && type.Name.EndsWith("ViewComponent", StringComparison.OrdinalIgnoreCase)) || HasOrInherits(type, "ViewComponentAttribute")) && !HasOrInherits(type, "NonViewComponentAttribute")) return Part.ViewComponent;
        if (((hasMvc && type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)) || HasOrInherits(type, "ControllerAttribute")) && !HasOrInherits(type, "NonControllerAttribute")) return Part.Controller;
        return Part.None;
    }

    /// <summary>Whether it calls this method of such a class, or of one that the class derives from.</summary>
    public static bool Calls(Part part, IMethodSymbol method)
    {
        if (method is not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public, IsStatic: false, IsAbstract: false, IsGenericMethod: false }) return false;
        return part switch
        {
            Part.Controller => !Has(method, "NonActionAttribute") && !(method.Name == "Dispose" && method.Parameters.IsEmpty),
            Part.Page => !Has(method, "NonHandlerAttribute") && Verbs.Any(v => method.Name.StartsWith("On" + v, StringComparison.Ordinal) && (method.Name.Length == v.Length + 2 || !char.IsLower(method.Name[v.Length + 2]))),
            Part.ViewComponent => method.Name is "Invoke" or "InvokeAsync",
            _ => false,
        };
    }

    /// <summary>What it does with a property: set it from a request, a service, markup or the state it kept, and for some also read it again.</summary>
    public static Use Fills(IPropertySymbol property)
    {
        var use = Use.None;
        foreach (var attribute in property.GetAttributes().Select(a => a.AttributeClass).OfType<INamedTypeSymbol>().Where(IsWeb))
        {
            if (attribute.Name is "ParameterAttribute" or "InjectAttribute" or "TempDataAttribute" or "ViewDataAttribute" or "PersistentStateAttribute" || Derives(attribute, "CascadingParameterAttributeBase")) use |= Use.Read | Use.Write | Use.Framework;
            else if (attribute.Name == "BindPropertyAttribute" || attribute.AllInterfaces.Any(i => i.Name == "IBindingSourceMetadata")) use |= Use.Write | Use.Framework;
        }
        return use;
    }

    /// <summary>Whether every property of the class that others can set is filled.</summary>
    public static bool FillsAll(Part part, INamedTypeSymbol type) => part == Part.TagHelper || HasOrInherits(type, "BindPropertiesAttribute");

    public static bool IsHub(INamedTypeSymbol type) => Derives(type, "Hub");

    public static bool IsComponent(INamedTypeSymbol type) => type.AllInterfaces.Any(i => Is(i, "IComponent"));

    /// <summary>The result writes out the value that it is made with.</summary>
    public static bool IsResult(INamedTypeSymbol type) => Derives(type, "ObjectResult") || Derives(type, "JsonResult");

    private static bool Derives(INamedTypeSymbol type, string name)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (Is(t, name)) return true;
        }
        return false;
    }

    private static bool HasOrInherits(INamedTypeSymbol type, string attribute)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.GetAttributes().Any(a => Is(a.AttributeClass, attribute))) return true;
        }
        return false;
    }

    private static bool Has(IMethodSymbol method, string attribute)
    {
        for (var m = method; m is not null; m = m.OverriddenMethod)
        {
            if (m.GetAttributes().Any(a => Is(a.AttributeClass, attribute))) return true;
        }
        return false;
    }

    private static bool Is(INamedTypeSymbol? type, string name) => type?.Name == name && IsWeb(type);

    private static bool IsWeb(INamedTypeSymbol type) => type.ContainingNamespace?.ToDisplayString().StartsWith(Namespace, StringComparison.Ordinal) == true;
}
