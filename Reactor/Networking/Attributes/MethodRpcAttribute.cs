using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Hazel;
using Reactor.Networking.Rpc;
using Reactor.Utilities;

namespace Reactor.Networking.Attributes;

/// <summary>
/// Automatically registers a method rpc.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MethodRpcAttribute : Attribute
{
    private static readonly HashSet<Assembly> _registeredAssemblies = new();

    /// <summary>
    /// Gets the id of the rpc.
    /// </summary>
    public uint Id { get; }

    /// <summary>
    /// Gets or sets the send option of the rpc.
    /// </summary>
    public SendOption SendOption { get; set; } = SendOption.Reliable;

    /// <summary>
    /// Gets or sets the local handling of the rpc.
    /// </summary>
    public RpcLocalHandling LocalHandling { get; set; } = RpcLocalHandling.Before;

    /// <summary>
    /// Gets or sets a value indicating whether the rpc should be sent immediately.
    /// </summary>
    [Obsolete("Non-immediate RPCs were removed in 2025.5.20. All RPCs are immediate. This property will be removed in a future version.", true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool SendImmediately { get; set; } = true;

    /// <summary>
    /// Initializes a new instance of the <see cref="MethodRpcAttribute"/> class.
    /// </summary>
    /// <param name="id">The id of the rpc.</param>
    public MethodRpcAttribute(uint id)
    {
        Id = id;
    }

    /// <inheritdoc cref="MethodRpcAttribute(uint)"/>
    public MethodRpcAttribute(object id)
    {
        if (id is not Enum)
            throw new ArgumentException("The id must either be uint or an enum value.", nameof(id));

        Id = Convert.ToUInt32(id, NumberFormatInfo.InvariantInfo);
    }

    /// <summary>
    /// Registers all method rpc's annotated with <see cref="MethodRpcAttribute"/> in the specified <paramref name="assembly"/>.
    /// </summary>
    /// <remarks>This is called automatically on plugin assemblies so you probably don't need to call this.</remarks>
    /// <param name="assembly">The assembly to search.</param>
    /// <param name="plugin">The plugin to register the rpc to.</param>
    public static void Register(Assembly assembly, BasePlugin plugin)
    {
        if (!_registeredAssemblies.Add(assembly)) return;

        var methods = assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly));

        foreach (var method in methods)
        {
            var attribute = method.GetCustomAttribute<MethodRpcAttribute>();
            if (attribute == null)
            {
                continue;
            }

            try
            {
                var customRpc = new MethodRpc(plugin, method, attribute.Id, attribute.SendOption, attribute.LocalHandling);
                PluginSingleton<ReactorPlugin>.Instance.CustomRpcManager.Register(customRpc);
            }
            catch (Exception e)
            {
                Warning($"Failed to register {method.FullDescription()}: {e}");
            }
        }
    }

    internal static void Initialize()
    {
        IL2CPPChainloader.Instance.PluginLoad += (_, assembly, plugin) => Register(assembly, plugin);
    }
}
