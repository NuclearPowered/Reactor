using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hazel;
using Reactor.Networking.Extensions;
using UnityEngine;

namespace Reactor.Networking.Serialization;

/// <summary>
/// Provides de/serializing of objects from/into <see cref="MessageReader"/>/<see cref="MessageWriter"/>.
/// </summary>
public static class MessageSerializer
{
    private static ConcurrentDictionary<(Type Type, SearchMode Mode), UnsafeMessageConverter?> MessageConverterMap { get; } = new();
    private static List<UnsafeMessageConverter> MessageConverters { get; } = new();
    private static List<Type> GenericConverters { get; } = new();

    private enum SearchMode
    {
        Basic,
        Generic,
        Combined,
    }

    private sealed class DelegateMessageConverter<T> : MessageConverter<T>
    {
        private readonly Action<MessageWriter, T> _writer;
        private readonly Func<MessageReader, T> _reader;

        public DelegateMessageConverter(Action<MessageWriter, T> writer, Func<MessageReader, T> reader)
        {
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        }

        public override void Write(MessageWriter writer, T value) => _writer(writer, value);

        public override T Read(MessageReader reader, Type objectType) => _reader(reader);
    }

    internal static void WarmUp()
    {
        MessageConverterMap.Clear();

        foreach (var type in _basicWriters.Keys)
            WarmUp(type, true);
    }

    /// <summary>
    /// Registers a MessageConverter type.
    /// </summary>
    /// <param name="type">The Type of the MessageConverter to be registered.</param>
    public static void Register(Type type)
    {
        if (type.IsGenericTypeDefinition)
        {
            var baseType = type.BaseType;
            var isUnsafeConverter = baseType == typeof(UnsafeMessageConverter);
            var isMessageConverterT = baseType != null && baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(MessageConverter<>);

            if (!isMessageConverterT && !isUnsafeConverter)
                throw new InvalidOperationException($"{type.Name} must directly inherit from either MessageConverter<T> or UnsafeMessageConverter.");

            GenericConverters.Add(type);
        }
        else
        {
            var messageConverter = (UnsafeMessageConverter) CreateObject(type)!;
            MessageConverters.Add(messageConverter);
        }
    }

    /// <summary>
    /// Registers simple delegates to read and write a particular type.
    /// </summary>
    /// <typeparam name="T">The type to register.</typeparam>
    /// <param name="writer">The writer delegate.</param>
    /// <param name="reader">The reader delegate.</param>
    public static void Register<T>(Action<MessageWriter, T> writer, Func<MessageReader, T> reader)
    {
        var type = typeof(T);

        if (_basicReaders.ContainsKey(type) || _basicWriters.ContainsKey(type))
            throw new ArgumentException($"Cannot override reading and writing for existing basic type {type.Name}", nameof(T));

        var converter = new DelegateMessageConverter<T>(writer, reader);
        MessageConverters.Add(converter);

        MessageConverterMap.TryRemove((type, SearchMode.Basic), out _);
        MessageConverterMap.TryRemove((type, SearchMode.Combined), out _);
    }

    /// <summary>
    /// Pre-caches the converter search for the provided type, preventing freeze frames for the first RPC call.
    /// </summary>
    /// <param name="type">The type to warm up.</param>
    /// <param name="warmArray">An optional flag to allow warming up the array counterpart.</param>
    public static void WarmUp(Type type, bool warmArray = false)
    {
        FindConverter(type);

        if (warmArray)
            FindConverter(type.MakeArrayType());
    }

    /// <summary>
    /// Finds a MessageConverter for the specified <paramref name="type"/> by checking basic converters first, then generic converters.
    /// </summary>
    /// <param name="type">The type of the object.</param>
    /// <returns>A MessageConverter that can convert the specified <see cref="Type"/>.</returns>
    public static UnsafeMessageConverter? FindConverter(Type type)
        => ResolveAndCache(type, SearchMode.Combined);

    /// <summary>
    /// Finds a MessageConverter for the specified <paramref name="type"/> using basic converters.
    /// </summary>
    /// <param name="type">The type of the object.</param>
    /// <returns>A MessageConverter that can convert the specified <see cref="Type"/>.</returns>
    public static UnsafeMessageConverter? FindBasicConverter(Type type)
        => ResolveAndCache(type, SearchMode.Basic);

    /// <summary>
    /// Finds and builds a MessageConverter for the specified <paramref name="type"/> using a registered generic converter.
    /// </summary>
    /// <param name="type">The type of the object.</param>
    /// <returns>A MessageConverter that can convert the specified <see cref="Type"/>.</returns>
    public static UnsafeMessageConverter? FindGenericConverter(Type type)
        => ResolveAndCache(type, SearchMode.Generic);

    private static UnsafeMessageConverter? ResolveAndCache(Type type, SearchMode mode) => MessageConverterMap.GetOrAdd((type, mode), Resolve);

    private static UnsafeMessageConverter? Resolve((Type Type, SearchMode Mode) key) => key.Mode switch
    {
        SearchMode.Basic => FindBasicConverterInternal(key.Type),
        SearchMode.Generic => FindGenericConverterInternal(key.Type),
        SearchMode.Combined => FindBasicConverter(key.Type) ?? FindGenericConverter(key.Type),
        _ => null,
    };

    private static UnsafeMessageConverter? FindBasicConverterInternal(Type type)
    {
        return MessageConverters.SingleOrDefault(x => x.CanConvert(type));
    }

    private static UnsafeMessageConverter? FindGenericConverterInternal(Type type)
    {
        foreach (var converterTypeDef in GenericConverters)
        {
            var mappedArgs = MapGenericArguments(converterTypeDef, type);

            if (mappedArgs == null)
                continue;

            var converterParams = converterTypeDef.GetGenericArguments();
            var validationState = new bool?[converterParams.Length];
            var allSatisfy = true;

            for (var i = 0; i < mappedArgs.Length; i++)
            {
                if (SatisfiesConstraints(i, mappedArgs, converterParams, validationState))
                    continue;

                allSatisfy = false;
                break;
            }

            if (!allSatisfy)
                continue;

            var genericConverterType = converterTypeDef.MakeGenericType(mappedArgs);
            var converterInstance = (UnsafeMessageConverter) CreateObject(genericConverterType)!;

            if (converterInstance.CanConvert(type))
                return converterInstance;
        }

        return null;
    }

    private static Type[]? MapGenericArguments(Type converterTypeDef, Type targetType)
    {
        var baseType = converterTypeDef.BaseType;

        if (baseType == null)
            return null;

        var converterParams = converterTypeDef.GetGenericArguments();
        var mappedArgs = new Type[converterParams.Length];

        if (baseType == typeof(UnsafeMessageConverter))
        {
            if (converterParams.Length == 1)
            {
                mappedArgs[0] = targetType;
            }
            else if (targetType.IsGenericType && converterParams.Length == targetType.GetGenericArguments().Length)
            {
                var targetArgs = targetType.GetGenericArguments();

                for (var i = 0; i < targetArgs.Length; i++)
                    mappedArgs[i] = targetArgs[i];
            }
            else
            {
                return null;
            }
        }
        else if (baseType.IsGenericType)
        {
            var templateType = baseType.GetGenericArguments()[0];

            if (!TryMatchType(templateType, targetType, mappedArgs))
                return null;
        }
        else
        {
            return null;
        }

        // Infer unmapped parameters
        bool progress;

        do
        {
            progress = false;

            for (var i = 0; i < converterParams.Length; i++)
            {
                var mapped = mappedArgs[i];

                if (mapped == null)
                    continue;

                foreach (var constraint in converterParams[i].GetGenericParameterConstraints())
                {
                    if (!constraint.IsGenericType || !constraint.ContainsGenericParameters)
                        continue;

                    var matchInHierarchy = FindGenericMatchInHierarchy(mapped, constraint.GetGenericTypeDefinition());

                    if (matchInHierarchy == null)
                        return null;

                    var beforeCount = mappedArgs.Count(t => t != null);

                    if (!TryMatchType(constraint, matchInHierarchy, mappedArgs))
                        return null;

                    if (mappedArgs.Count(t => t != null) > beforeCount)
                        progress = true;
                }
            }
        }
        while (progress && Array.Exists(mappedArgs, t => t == null));

        return Array.Exists(mappedArgs, t => t == null) ? null : mappedArgs!;
    }

    private static bool TryMatchType(Type templateType, Type targetType, Type?[] mappedArgs)
    {
        if (templateType.IsGenericParameter)
        {
            var pos = templateType.GenericParameterPosition;

            if (mappedArgs[pos] != null)
                return mappedArgs[pos] == targetType;

            mappedArgs[pos] = targetType;
            return true;
        }

        if (templateType.IsArray && targetType.IsArray)
        {
            return templateType.GetArrayRank() == targetType.GetArrayRank()
                && TryMatchType(templateType.GetElementType()!, targetType.GetElementType()!, mappedArgs);
        }

        if (!templateType.IsGenericType || !targetType.IsGenericType)
            return templateType == targetType;

        if (templateType.GetGenericTypeDefinition() != targetType.GetGenericTypeDefinition())
            return false;

        var templateArgs = templateType.GetGenericArguments();
        var targetArgs = targetType.GetGenericArguments();

        for (var i = 0; i < templateArgs.Length; i++)
        {
            if (!TryMatchType(templateArgs[i], targetArgs[i], mappedArgs))
                return false;
        }

        return true;
    }

    private static Type? FindGenericMatchInHierarchy(Type concreteType, Type genericTypeDef)
    {
        if (genericTypeDef.IsInterface)
        {
            if (concreteType.IsInterface && concreteType.IsGenericType && concreteType.GetGenericTypeDefinition() == genericTypeDef)
                return concreteType;

            return concreteType.GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == genericTypeDef);
        }

        for (var current = concreteType; current != null && current != typeof(object); current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == genericTypeDef)
                return current;
        }

        return null;
    }

    private static bool SatisfiesConstraints(int index, Type[] mappedArgs, Type[] converterParams, bool?[] validationState)
    {
        if (validationState[index].HasValue)
            return validationState[index]!.Value;

        // Default to true during recursion to prevent infinite loops on cyclic constraints
        validationState[index] = true;

        var targetType = mappedArgs[index];
        var genericParam = converterParams[index];
        var attributes = genericParam.GenericParameterAttributes;

        // struct constraint
        if (attributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint))
        {
            if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) != null)
                return (validationState[index] = false).Value;
        }

        // class constraint
        if (attributes.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint) && targetType.IsValueType)
            return (validationState[index] = false).Value;

        // new() constraint
        if (attributes.HasFlag(GenericParameterAttributes.DefaultConstructorConstraint)
            && !targetType.IsValueType
            && (targetType.IsAbstract || targetType.GetConstructor(Type.EmptyTypes) == null))
        {
            return (validationState[index] = false).Value;
        }

        // notnull constraint
        if (HasNotNullConstraint(genericParam) && Nullable.GetUnderlyingType(targetType) != null)
            return (validationState[index] = false).Value;

        // Explicit type constraints
        foreach (var constraint in genericParam.GetGenericParameterConstraints())
        {
            if (constraint == typeof(Enum))
            {
                if (!targetType.IsEnum)
                    return (validationState[index] = false).Value;
            }
            else
            {
                var closedConstraint = CloseConstraint(constraint, mappedArgs, converterParams, validationState);

                if (closedConstraint == null || !closedConstraint.IsAssignableFrom(targetType))
                    return (validationState[index] = false).Value;
            }
        }

        return true;
    }

    private static bool HasNotNullConstraint(Type genericParam)
    {
        var nullableAttr = genericParam.CustomAttributes
            .FirstOrDefault(a => a.AttributeType.Name == "NullableAttribute");

        if (nullableAttr is { ConstructorArguments.Count: 1 })
        {
            var arg = nullableAttr.ConstructorArguments[0];

            if (arg.ArgumentType == typeof(byte))
                return (byte) arg.Value! == 1;

            if (arg.ArgumentType == typeof(byte[]) && arg.Value is IReadOnlyCollection<CustomAttributeTypedArgument> { Count: > 0 } bytes)
                return (byte) bytes.First().Value! == 1;
        }

        var contextAttr = genericParam.DeclaringType?.CustomAttributes
            .FirstOrDefault(a => a.AttributeType.Name == "NullableContextAttribute");

        if (contextAttr is { ConstructorArguments.Count: 1 })
            return (byte) contextAttr.ConstructorArguments[0].Value! == 1;

        return false;
    }

    private static Type? CloseConstraint(Type constraint, Type[] mappedArgs, Type[] converterParams, bool?[] validationState)
    {
        if (constraint.IsGenericParameter)
        {
            var pos = constraint.GenericParameterPosition;
            if (pos >= mappedArgs.Length)
                return null;

            // Validate referenced parameter (e.g., TAsset) before using it to close a generic constraint
            return SatisfiesConstraints(pos, mappedArgs, converterParams, validationState)
                ? mappedArgs[pos]
                : null;
        }

        if (!constraint.IsGenericType || !constraint.ContainsGenericParameters)
            return constraint;

        var args = constraint.GetGenericArguments();

        for (var i = 0; i < args.Length; i++)
        {
            var closedArg = CloseConstraint(args[i], mappedArgs, converterParams, validationState);

            if (closedArg == null)
                return null;

            args[i] = closedArg;
        }

        return constraint.GetGenericTypeDefinition().MakeGenericType(args);
    }

    /// <summary>
    /// Serializes <paramref name="args"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="args">The args to be written.</param>
    public static void Serialize(this MessageWriter writer, params object[] args)
    {
        foreach (var arg in args)
        {
            writer.Serialize(arg);
        }
    }

    private static readonly Dictionary<Type, Action<MessageWriter, object>> _basicWriters = new()
    {
        [typeof(int)] = (w, o) => w.WritePacked((int) o),
        [typeof(uint)] = (w, o) => w.WritePacked((uint) o),
        [typeof(byte)] = (w, o) => w.Write((byte) o),
        [typeof(float)] = (w, o) => w.Write((float) o),
        [typeof(sbyte)] = (w, o) => w.Write((sbyte) o),
        [typeof(ushort)] = (w, o) => w.Write((ushort) o),
        [typeof(short)] = (w, o) => w.Write((short) o),
        [typeof(bool)] = (w, o) => w.Write((bool) o),
        [typeof(ulong)] = (w, o) => w.WritePacked((ulong) o),
        [typeof(long)] = (w, o) => w.WritePacked((long) o),
        [typeof(Vector2)] = (w, o) => w.Write((Vector2) o),
        [typeof(string)] = (w, o) => w.Write((string) o),
        [typeof(Color)] = (w, o) => w.Write((Color) o),
        [typeof(Color32)] = (w, o) => w.Write((Color32) o),
    };

    /// <summary>
    /// Serializes an <paramref name="object"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="object">The <see cref="object"/> to be written.</param>
    public static void Serialize(this MessageWriter writer, object @object)
    {
        if (@object == null)
            throw new ArgumentNullException(nameof(@object), "Cannot serialize a null object.");

        var type = @object.GetType();

        var converter = FindConverter(type);

        if (converter != null)
        {
            converter.UnsafeWrite(writer, @object);
            return;
        }

        if (_basicWriters.TryGetValue(type, out var writeAction))
        {
            writeAction(writer, @object);
            return;
        }

        if (@object is Enum e)
        {
            writer.Write(e);
            return;
        }

        if (@object is INetSerializable netSerializable)
        {
            netSerializable.WriteTo(writer);
            return;
        }

        if (type.IsSZArray)
        {
            var array = (Array) @object;
            writer.WritePacked(array.Length);

            foreach (var element in array)
                writer.Serialize(element);

            return;
        }

        throw new NotSupportedException("Couldn't serialize " + type.Name);
    }

    /// <summary>
    /// Deserializes a generic <typeparamref name="T"/> value from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <typeparam name="T">The type to be read.</typeparam>
    /// <returns>A generic <typeparamref name="T"/> value from the <paramref name="reader"/>.</returns>
    public static T Deserialize<T>(this MessageReader reader) => (T) reader.Deserialize(typeof(T));

    private static readonly Dictionary<Type, Func<MessageReader, object>> _basicReaders = new()
    {
        [typeof(int)] = reader => reader.ReadPackedInt32(),
        [typeof(uint)] = reader => reader.ReadPackedUInt32(),
        [typeof(byte)] = reader => reader.ReadByte(),
        [typeof(float)] = reader => reader.ReadSingle(),
        [typeof(sbyte)] = reader => reader.ReadSByte(),
        [typeof(ushort)] = reader => reader.ReadUInt16(),
        [typeof(short)] = reader => reader.ReadInt16(),
        [typeof(bool)] = reader => reader.ReadBoolean(),
        [typeof(Vector2)] = reader => reader.ReadVector2(),
        [typeof(string)] = reader => reader.ReadString(),
        [typeof(ulong)] = reader => reader.ReadPackedUInt64(),
        [typeof(long)] = reader => reader.ReadPackedInt64(),
        [typeof(Color)] = reader => reader.ReadColor(),
        [typeof(Color32)] = reader => reader.ReadColor32(),
    };

    /// <summary>
    /// Deserializes an <see cref="object"/> of <paramref name="objectType"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <param name="objectType">The <see cref="Type"/> of the object.</param>
    /// <returns>An <see cref="object"/> from the <paramref name="reader"/>.</returns>
    public static object Deserialize(this MessageReader reader, Type objectType)
    {
        var converter = FindConverter(objectType);

        if (converter != null)
        {
            return converter.UnsafeRead(reader, objectType);
        }

        if (_basicReaders.TryGetValue(objectType, out var readDel))
        {
            return readDel(reader);
        }

        if (objectType.IsEnum)
        {
            return reader.ReadEnum(objectType);
        }

        if (objectType.IsAssignableTo(typeof(INetSerializable)))
        {
            var instance = (INetSerializable) CreateObject(objectType);
            instance.ReadFrom(reader);
            return instance;
        }

        if (objectType.IsSZArray)
        {
            var count = reader.ReadPackedInt32();
            var elemType = objectType.GetElementType()!;
            var array = Array.CreateInstance(elemType, count);

            for (var i = 0; i < count; i++)
                array.SetValue(reader.Deserialize(elemType), i);

            return array;
        }

        throw new NotSupportedException("Couldn't deserialize " + objectType.Name);
    }

    private static readonly ConcurrentDictionary<Type, ConstructorInfo?> _constructors = new();

    private static object CreateObject(Type objectType)
    {
        if (objectType.IsValueType)
            return Activator.CreateInstance(objectType)!;

        var construct = _constructors.GetOrAdd(objectType, GetConstruct);

        if (construct != null)
            return construct.Invoke(null);

        Warning($"{objectType.Name} does not have a parameterless constructor. It is highly recommended that one is added so that field initialisers are not skipped.");
        return RuntimeHelpers.GetUninitializedObject(objectType);
    }

    private static ConstructorInfo? GetConstruct(Type type) => type.GetConstructor(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
}
