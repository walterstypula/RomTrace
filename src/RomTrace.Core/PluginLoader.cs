using System.Reflection;
using System.Runtime.Loader;
using RomTrace.PluginApi;

namespace RomTrace.Core;

/// <summary>
/// Finds external device plugins: DLLs in the plugin folders with public classes that
/// implement <see cref="IExternalDataSource"/>.
/// </summary>
/// <remarks>
/// Each plugin goes in a folder of its own, named after its DLL, with any DLLs it needs next
/// to it:
/// <code>
/// plugins\MyWideband\MyWideband.dll
/// plugins\MyWideband\SomeLibraryItUses.dll
/// </code>
/// Each plugin is loaded into an AssemblyLoadContext of its own, so two plugins can use
/// different versions of the same library without getting in each other's way.
/// </remarks>
public static class PluginLoader
{
    /// <summary>
    /// Loads every plugin in each of <paramref name="pluginFolders"/>. A plugin that can't be
    /// loaded doesn't stop the others: it's skipped, and <see cref="PluginScan.Problems"/> says why.
    /// </summary>
    /// <remarks>
    /// If two of the folders have a plugin with the same name, the one in the earlier folder is
    /// used, and the other is skipped.
    /// </remarks>
    public static PluginScan Load(params IEnumerable<string> pluginFolders)
    {
        var deviceTypes = new List<DeviceType>();
        var problems = new List<string>();
        var loadedFrom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // plugin name -> its folder

        foreach (string pluginsFolder in pluginFolders.Where(Directory.Exists))
        {
            string[] folders;
            try
            {
                folders = Directory.GetDirectories(pluginsFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Couldn't look in {pluginsFolder}: {ex.Message}");
                continue;
            }

            foreach (string folder in folders.Order())
            {
                string pluginName = Path.GetFileName(folder);
                string dllPath = Path.Combine(folder, pluginName + ".dll");
                if (!File.Exists(dllPath))
                {
                    problems.Add($"{folder} has no {pluginName}.dll. A plugin's DLL must be named after its folder.");
                    continue;
                }

                if (loadedFrom.TryGetValue(pluginName, out string? earlier))
                {
                    problems.Add($"Skipped {folder}, because {earlier} has a plugin of the same name and its plugin folder comes first.");
                    continue;
                }

                loadedFrom[pluginName] = folder;

                try
                {
                    deviceTypes.AddRange(LoadPlugin(dllPath, problems));
                }
                catch (Exception ex)
                {
                    // Anything can go wrong with someone else's DLL: not .NET, built for another
                    // version, a constructor that throws... Skip it, and say why.
                    Exception cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                    problems.Add($"Couldn't load {dllPath}: {cause.Message}");
                }
            }
        }

        return new PluginScan(deviceTypes.OrderBy(type => type.Name).ToList(), problems);
    }

    private static List<DeviceType> LoadPlugin(string dllPath, List<string> problems)
    {
        Assembly assembly = new PluginLoadContext(dllPath).LoadFromAssemblyPath(dllPath);

        var deviceTypes = new List<DeviceType>();
        foreach (Type type in assembly.GetExportedTypes())
        {
            if (!type.IsClass || type.IsAbstract || !typeof(IExternalDataSource).IsAssignableFrom(type))
            {
                continue;
            }

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                problems.Add($"{type.FullName} in {dllPath} needs a public constructor with no parameters.");
                continue;
            }

            Func<IExternalDataSource> create = () => (IExternalDataSource)Activator.CreateInstance(type)!;

            // Make one just to ask its name. It hasn't connected to anything, so it's fine to dispose straight away.
            string name;
            using (IExternalDataSource sample = create())
            {
                name = sample.Name;
            }

            deviceTypes.Add(new DeviceType(name, create));
        }

        if (deviceTypes.Count == 0)
        {
            problems.Add($"{dllPath} has no public class that implements {nameof(IExternalDataSource)}.");
        }

        return deviceTypes;
    }

    /// <summary>
    /// Loads one plugin and the DLLs next to it, apart from the app's own DLLs.
    /// </summary>
    private sealed class PluginLoadContext(string pluginPath) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(pluginPath))
    {
        // Works out where the plugin's dependencies are, from its .deps.json or its folder.
        private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

        private static readonly string PluginApiName = typeof(IExternalDataSource).Assembly.GetName().Name!;

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            // The plugin must use the app's copy of RomTrace.PluginApi. With a copy of its own,
            // its IExternalDataSource would be a different type from the app's, and wouldn't fit.
            if (assemblyName.Name == PluginApiName)
            {
                return null;
            }

            // null means "not one of the plugin's own DLLs": .NET then uses the app's copy.
            string? path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
        }
    }
}

/// <summary>
/// One kind of external device a plugin supplies: its name for the Device list, and how to make one.
/// </summary>
public sealed record DeviceType(string Name, Func<IExternalDataSource> Create)
{
    // The Device list calls ToString to decide what text to show.
    public override string ToString() => Name;
}

/// <summary>
/// What <see cref="PluginLoader.Load"/> found: the devices it can offer, and any plugins it had to skip.
/// </summary>
public sealed record PluginScan(List<DeviceType> DeviceTypes, List<string> Problems);
