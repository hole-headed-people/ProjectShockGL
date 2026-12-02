using System.Reflection;
using ProjectShockGL.Core;

namespace ProjectShockGLEditor;

internal static class EntityClassCatalog
{
    internal static Type[] GetClasses()
    {
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic)
            .SelectMany(GetTypes)
            .Where(type => type.IsClass && type.IsVisible && !type.IsAbstract &&
                !type.ContainsGenericParameters && typeof(Entity).IsAssignableFrom(type) &&
                type.GetConstructor(Type.EmptyTypes) != null)
            .Distinct()
            .OrderBy(type => type.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(type => type.Assembly.GetName().Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static string GetClassName(Type type)
    {
        return $"{type.FullName}, {type.Assembly.GetName().Name}";
    }

    internal static bool Matches(Type type, string search)
    {
        return GetClassName(type).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<Type> GetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            return error.Types.OfType<Type>();
        }
        catch (Exception error) when (error is NotSupportedException or FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return [];
        }
    }
}
