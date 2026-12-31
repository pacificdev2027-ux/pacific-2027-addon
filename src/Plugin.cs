using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using AnchorChain;
using BepInEx.Logging;

namespace Pacific2027;

/// <summary>
/// Pacific 2027 add-on for Dynamic Campaign Mod. Loaded by Keel / AnchorChain after the core ("dynamiccampaignmod",
/// version-checked: the loader skips the add-on with a clear message if the core is missing or too old).
/// The add-on never copies the core: it adds the campaign as data and its own systems as Harmony patches.
/// With R.A.T.S. Rigging switched on it starts through Rigging and gets an Options tab.
/// </summary>
[ACPlugin(Id, Name, Version, new string[] { }, new string[] { "dynamiccampaignmod" })]
[ACDependency("dynamiccampaignmod", "1.0.3", null)]
public sealed class Plugin : IAnchorChainMod
{
    public const string Id = "local.pacific2027.dcm";
    public const string Name = "Pacific 2027 (DCM add-on)";
    public const string Version = "0.6.0";

    internal const string CoreAssembly = "DynamicCampaignMod";

    internal static ManualLogSource Log;
    private static bool _started;

    public void TriggerEntryPoint()
    {
        if (_started) return;
        _started = true;
        Log = Logger.CreateLogSource(Name);
        Log.LogInfo($"{Name} {Version} starting.");

        if (!Loaded(CoreAssembly, out var coreVersion))
        {
            Log.LogWarning("Dynamic Campaign Mod is not loaded (not installed or switched off). The add-on stays idle.");
            return;
        }
        Log.LogInfo($"Found Dynamic Campaign Mod {coreVersion}.");

        if (Loaded(RiggingBridge.Assembly, out var rigVersion) && StartWithRigging())
        {
            Log.LogInfo($"Started through R.A.T.S. Rigging {rigVersion}: settings are in Options > Pacific 2027.");
            return;
        }
        Settings.Load();
        Start();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool StartWithRigging() => RiggingBridge.TryStart(Start);

    // Kept out of TriggerEntryPoint so the JIT never touches core types when the core is missing.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Start()
    {
        try
        {
            Patches.Install();
        }
        catch (Exception ex)
        {
            Log.LogError("Start-up failed, the add-on stays idle: " + ex);
        }
    }

    private static bool Loaded(string assembly, out string version)
    {
        version = null;
        foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
        {
            AssemblyName n;
            try { n = a.GetName(); } catch { continue; }
            if (n.Name == assembly)
            {
                version = n.Version?.ToString() ?? "?";
                return true;
            }
        }
        return false;
    }
}
