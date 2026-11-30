using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Android mods are loaded into a small isolated context. When a mod was
// compiled against an older DuckGame build, bind it to the running assembly
// instead of failing on the version number.
internal sealed class AndroidModLoadContext : AssemblyLoadContext
{
    private readonly string _directory;

    public AndroidModLoadContext(string directory) : base(false)
    {
        _directory = directory ?? string.Empty;
    }

    protected override Assembly Load(AssemblyName name)
    {
        if (string.Equals(name.Name, "DuckGame", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name.Name, typeof(DuckGame.ModLoader).Assembly.GetName().Name,
                StringComparison.OrdinalIgnoreCase))
        {
            return typeof(DuckGame.ModLoader).Assembly;
        }

        foreach (Assembly loaded in Default.Assemblies)
        {
            if (string.Equals(loaded.GetName().Name, name.Name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return loaded;
            }
        }

        try
        {
            string local = Path.Combine(_directory, name.Name + ".dll");
            if (File.Exists(local))
            {
                return LoadFromStream(File.OpenRead(local));
            }
        }
        catch
        {
        }
        return null;
    }
}

namespace XnaToFna
{
    public static class XnaToFnaHelper
    {
        public static string FixPath(string path) => path?.Replace('\\', '/');
        public static string GetActualCaseForFileName(string path, bool ignoreCase = false) => path;
        public static string GetPathAfterUserHome(string path) => path;
        public static void Log(string text) { }
        public static int MaximumGamepadCount = 8;
    }

    public class XnaToFnaMapping
    {
        public string From;
        public string To;
        public XnaToFnaMapping() { }
        public XnaToFnaMapping(string from, string to) { From = from; To = to; }
    }

    public class XnaToFnaUtil : IDisposable
    {
        public static Version RemapVersion = new Version(1, 0, 0, 0);
        public static Assembly ThisAssembly => typeof(XnaToFnaUtil).Assembly;

        public List<XnaToFnaMapping> Mappings { get; } = new List<XnaToFnaMapping>();
        public XnaToFnaModder Modder { get; } = new XnaToFnaModder();

        public XnaToFnaUtil() { }
        public XnaToFnaUtil(string path) { }

        public void ScanPath(string path) { }
        public void RelinkAll() { }
        public Assembly RelinkToAssemblyToFile(ModuleDefinition module, string path)
        {
            // Android has no MonoMod/XnaToFna relinker. Load the mod assembly
            // directly so portable mods can at least be probed; unsupported
            // assemblies throw and are reported by the mod status viewer.
            try
            {
                string source = module?.FileName;
                if (!string.IsNullOrEmpty(source) && System.IO.File.Exists(source))
                {
                    var context = new AndroidModLoadContext(
                        System.IO.Path.GetDirectoryName(source));
                    using (FileStream stream = System.IO.File.OpenRead(source))
                    {
                        return context.LoadFromStream(stream);
                    }
                }
            }
            catch
            {
            }
            return null;
        }
        public void Dispose() { }
    }

    public class XnaToFnaModder
    {
        public DefaultAssemblyResolver AssemblyResolver { get; } = new DefaultAssemblyResolver();
        public ReaderParameters GenReaderParameters(bool readWrite) => new ReaderParameters
        {
            ReadWrite = readWrite,
            ReadingMode = ReadingMode.Deferred
        };
    }
}

namespace XnaToFna.ProxyDInput
{
    public class DInputState
    {
        public float leftX, leftY, leftZ, rightX, rightY, rightZ, slider1, slider2;
        public bool left, right, up, down;
        public List<bool> buttons = new List<bool>();
        internal bool connected;
    }

    public static class DInput
    {
        public static bool IsConnected(int player) => false;
        public static bool IsXInput(int player) => false;
        public static string GetProductName(int player) => "Android Controller " + (player + 1);
        public static string GetProductGUID(int player) => "";
        public static DInputState GetState(int player) => new DInputState();
    }
}

namespace MonoMod.Utils
{
    public static class MonoModExt
    {
        public static ModuleDefinition ReadModule(string path, ReaderParameters parameters) =>
            ModuleDefinition.ReadModule(path, parameters);
    }
}

// Original XnaToFna helper used by the desktop mod relinker.
//
// The name is all lower case, which CS8981 warns about because such names may
// become reserved for the language. Renaming is not possible from here: upstream
// ModLoader.cs both declares a local `really really = new really { ... }` and
// passes `really.ScanPath` as a predicate, so the type name is load-bearing.
// Suppressed locally instead of project-wide so the warning still fires if a
// different all-lower-case type appears.
#pragma warning disable CS8981
public class really
#pragma warning restore CS8981
{
    public AssemblyName name;
    public bool ScanPath(XnaToFna.XnaToFnaMapping mapping) => false;
}
