using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Hazel;
using Hazel.Udp;
using UnityEngine;

namespace Reactor.Networking.Extensions;

/// <summary>
/// Provides extension methods for <see cref="MessageWriter"/> and <see cref="MessageReader"/>.
/// </summary>
public static class ExtraMessageExtensions
{
    private const float MIN = -50f;
    private const float MAX = 50f;
    private const float DIFF = MAX - MIN;

    private static float ReverseLerp(float t)
    {
        return Mathf.Clamp01((t - MIN) / DIFF);
    }

    /// <summary>
    /// Writes a packed <see cref="long"/> value to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="long"/> to write.</param>
    public static void WritePacked(this MessageWriter writer, long value)
    {
        // From what I can tell from the publicly available source of Hazel, they just cast the int value to a uint??
        // Seems like they never heard of ZigZag encoding
        writer.WritePacked((ulong) ((value << 1) ^ (value >> 63)));
    }

    /// <summary>
    /// Writes a packed <see cref="ulong"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="ulong"/> to write.</param>
    public static void WritePacked(this MessageWriter writer, ulong value)
    {
        while (value >= 0x80)
        {
            writer.Write((byte) (value | 0x80));
            value >>= 7;
        }

        writer.Write((byte) value);
    }

    /// <summary>
    /// Writes a <see cref="Vector2"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="Vector2"/> to write.</param>
    public static void Write(this MessageWriter writer, Vector2 value)
    {
        var x = (ushort) (ReverseLerp(value.x) * ushort.MaxValue);
        var y = (ushort) (ReverseLerp(value.y) * ushort.MaxValue);

        writer.Write(x);
        writer.Write(y);
    }

    /// <summary>
    /// Writes an <see cref="Enum"/> value to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="Enum"/> to write.</param>
    public static void Write(this MessageWriter writer, Enum value)
    {
        var enumType = value.GetType();
        var underlying = Enum.GetUnderlyingType(enumType);
        var number = Convert.ChangeType(value, underlying, NumberFormatInfo.InvariantInfo);
        switch (number)
        {
            case byte b: writer.Write(b); break;
            case sbyte sb: writer.Write(sb); break;
            case ushort us: writer.Write(us); break;
            case short s: writer.Write(s); break;
            case uint ui: writer.Write(ui); break;
            case int i: writer.Write(i); break;
            case ulong ul: writer.Write(ul); break;
            case long l: writer.Write(l); break;
            default: throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported.");
        }
    }

    /// <summary>
    /// Writes a(n) <typeparamref name="T"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <typeparam name="T">The type of the enum.</typeparam>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <typeparamref name="T"/> to write.</param>
    public static void Write<T>(this MessageWriter writer, T value) where T : unmanaged, Enum => EnumDelegates<T>.Writer(writer, value);

    /// <summary>
    /// Writes a packed <typeparamref name="T"/> to the <paramref name="writer"/>.
    /// </summary>
    /// <typeparam name="T">The type of the enum.</typeparam>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <typeparamref name="T"/> to write.</param>
    public static void WritePacked<T>(this MessageWriter writer, T value) where T : unmanaged, Enum => EnumDelegates<T>.PackedWriter(writer, value);

    /// <summary>
    /// Writes a long value to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="long"/> to write.</param>
    public static void Write(this MessageWriter writer, long value)
    {
        writer.Write((byte) value);
        writer.Write((byte) (value >> 8));
        writer.Write((byte) (value >> 16));
        writer.Write((byte) (value >> 24));
        writer.Write((byte) (value >> 32));
        writer.Write((byte) (value >> 40));
        writer.Write((byte) (value >> 48));
        writer.Write((byte) (value >> 56));
    }

    /// <summary>
    /// Writes a color value to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="Color32"/> to write.</param>
    public static void Write(this MessageWriter writer, Color32 value)
    {
        writer.Write(value.r);
        writer.Write(value.g);
        writer.Write(value.b);
        writer.Write(value.a);
    }

    /// <summary>
    /// Writes a color value to the <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The <see cref="MessageWriter"/> to write to.</param>
    /// <param name="value">The <see cref="Color"/> to write.</param>
    public static void Write(this MessageWriter writer, Color value)
    {
        writer.Write(value.r);
        writer.Write(value.g);
        writer.Write(value.b);
        writer.Write(value.a);
    }

    /// <summary>
    /// Reads a packed <see cref="long"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>A <see cref="long"/> from the <paramref name="reader"/>.</returns>
    public static long ReadPackedInt64(this MessageReader reader)
    {
        // See comment in WritePacked(long)
        var val = reader.ReadPackedUInt64();
        return (long) (val >> 1) ^ -(long) (val & 1);
    }

    /// <summary>
    /// Reads a packed <see cref="ulong"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>A <see cref="ulong"/> from the <paramref name="reader"/>.</returns>
    public static ulong ReadPackedUInt64(this MessageReader reader)
    {
        var result = 0ul;
        var shift = 0;

        while (true)
        {
            var b = reader.ReadByte();
            result |= (ulong) (b & 0x7F) << shift;

            if ((b & 0x80) == 0)
                break;

            shift += 7;

            if (shift >= 70)
                throw new InvalidDataException("VarInt too long");
        }

        return result;
    }

    /// <summary>
    /// Reads a <see cref="Vector2"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>A <see cref="Vector2"/> from the <paramref name="reader"/>.</returns>
    public static Vector2 ReadVector2(this MessageReader reader)
    {
        var x = reader.ReadUInt16() / (float) ushort.MaxValue;
        var y = reader.ReadUInt16() / (float) ushort.MaxValue;

        return new Vector2(Mathf.Lerp(MIN, MAX, x), Mathf.Lerp(MIN, MAX, y));
    }

    /// <summary>
    /// Reads a(n) <typeparamref name="T"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <typeparam name="T">The <see cref="Enum"/> type to convert to.</typeparam>
    /// <returns>A(n) <typeparamref name="T"/> value from the <paramref name="reader"/>.</returns>
    public static T ReadEnum<T>(this MessageReader reader) where T : struct, Enum => EnumDelegates<T>.Reader(reader);

    /// <summary>
    /// Reads an <see cref="Enum"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <param name="enumType">The type of the enum.</param>
    /// <returns>An <see cref="Enum"/> value from the <paramref name="reader"/>.</returns>
    public static object ReadEnum(this MessageReader reader, Type enumType)
    {
        var underlying = Enum.GetUnderlyingType(enumType);
        object value = underlying.Name switch
        {
            nameof(Byte) => reader.ReadByte(),
            nameof(SByte) => reader.ReadSByte(),
            nameof(UInt16) => reader.ReadUInt16(),
            nameof(Int16) => reader.ReadInt16(),
            nameof(UInt32) => reader.ReadUInt32(),
            nameof(Int32) => reader.ReadInt32(),
            nameof(UInt64) => reader.ReadUInt64(),
            nameof(Int64) => reader.ReadInt64(),
            _ => throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported."),
        };

        return Enum.ToObject(enumType, value);
    }

    /// <summary>
    /// Reads a(n) packed <typeparamref name="T"/> from the <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <typeparam name="T">The <see cref="Enum"/> type to convert to.</typeparam>
    /// <returns>A(n) <typeparamref name="T"/> value from the <paramref name="reader"/>.</returns>
    public static T ReadPackedEnum<T>(this MessageReader reader) where T : struct, Enum => EnumDelegates<T>.PackedReader(reader);

    /// <summary>
    /// Reads a long value from a network message.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>The resulting long value from the <paramref name="reader"/>.</returns>
    public static long ReadInt64(this MessageReader reader)
    {
        var uval = (long) reader.ReadByte();
        uval |= (long) reader.ReadByte() << 8;
        uval |= (long) reader.ReadByte() << 16;
        uval |= (long) reader.ReadByte() << 24;
        uval |= (long) reader.ReadByte() << 32;
        uval |= (long) reader.ReadByte() << 40;
        uval |= (long) reader.ReadByte() << 48;
        uval |= (long) reader.ReadByte() << 56;
        return uval;
    }

    /// <summary>
    /// Reads a color value from a network message.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>The resulting Color32 value from the <paramref name="reader"/>.</returns>
    public static Color32 ReadColor32(this MessageReader reader) => new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());

    /// <summary>
    /// Reads a color value from a network message.
    /// </summary>
    /// <param name="reader">The <see cref="MessageReader"/> to read from.</param>
    /// <returns>The resulting Color value from the <paramref name="reader"/>.</returns>
    public static Color ReadColor(this MessageReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    /// <summary>
    /// Sends a message on the <paramref name="connection"/> with an <paramref name="ackCallback"/>.
    /// </summary>
    /// <param name="connection">The connection to send the message on.</param>
    /// <param name="msg">The message to send.</param>
    /// <param name="ackCallback">The callback to invoke when this packet is acknowledged.</param>
    public static void Send(this UdpConnection connection, MessageWriter msg, Action ackCallback)
    {
        if (msg.SendOption != SendOption.Reliable)
            throw new InvalidOperationException("Message SendOption has to be Reliable.");

        var buffer = new byte[msg.Length];
        Buffer.BlockCopy(msg.Buffer, 0, buffer, 0, msg.Length);

        connection.ResetKeepAliveTimer();

        connection.AttachReliableID(buffer, 1, ackCallback);
        connection.WriteBytesToConnection(buffer, buffer.Length);
    }

    private static class EnumDelegates<T> where T : struct, Enum
    {
        public static readonly Action<MessageWriter, T> Writer = GetWriter<T>();
        public static readonly Action<MessageWriter, T> PackedWriter = GetPackedWriter<T>();

        public static readonly Func<MessageReader, T> Reader = GetReader<T>();
        public static readonly Func<MessageReader, T> PackedReader = GetPackedReader<T>();
    }

    private static unsafe Action<MessageWriter, T> GetWriter<T>() where T : struct, Enum
    {
        var enumType = typeof(T);
        var underlying = Enum.GetUnderlyingType(enumType);
        return Unsafe.SizeOf<T>() switch
        {
            1 => (w, v) => w.Write(Unsafe.As<T, byte>(ref v)),
            2 => (w, v) => w.Write(Unsafe.As<T, ushort>(ref v)),
            4 => (w, v) => w.Write(Unsafe.As<T, uint>(ref v)),
            8 => (w, v) => w.Write(Unsafe.As<T, ulong>(ref v)),
            _ => throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported."),
        };
    }

    private static unsafe Action<MessageWriter, T> GetPackedWriter<T>() where T : struct, Enum
    {
        var enumType = typeof(T);
        var underlying = Enum.GetUnderlyingType(enumType);
        return Unsafe.SizeOf<T>() switch
        {
            1 => (w, v) => w.Write(Unsafe.As<T, byte>(ref v)),
            2 => (w, v) => w.Write(Unsafe.As<T, ushort>(ref v)),
            4 when underlying == typeof(int) => (w, v) => w.WritePacked(Unsafe.As<T, int>(ref v)),
            4 => (w, v) => w.WritePacked(Unsafe.As<T, uint>(ref v)),
            8 when underlying == typeof(long) => (w, v) => w.WritePacked(Unsafe.As<T, long>(ref v)),
            8 => (w, v) => w.WritePacked(Unsafe.As<T, ulong>(ref v)),
            _ => throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported."),
        };
    }

    private static unsafe Func<MessageReader, T> GetReader<T>() where T : struct, Enum
    {
        var enumType = typeof(T);
        var underlying = Enum.GetUnderlyingType(enumType);
        return Unsafe.SizeOf<T>() switch
        {
            1 => r => r.ReadByte().FastCast<byte, T>(),
            2 => r => r.ReadUInt16().FastCast<ushort, T>(),
            4 => r => r.ReadUInt32().FastCast<uint, T>(),
            8 => r => r.ReadUInt64().FastCast<ulong, T>(),
            _ => throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported."),
        };
    }

    private static unsafe Func<MessageReader, T> GetPackedReader<T>() where T : struct, Enum
    {
        var enumType = typeof(T);
        var underlying = Enum.GetUnderlyingType(enumType);
        return Unsafe.SizeOf<T>() switch
        {
            1 => r => r.ReadByte().FastCast<byte, T>(),
            2 => r => r.ReadUInt16().FastCast<ushort, T>(),
            4 when underlying == typeof(int) => r => r.ReadPackedInt32().FastCast<int, T>(),
            4 => r => r.ReadPackedUInt32().FastCast<uint, T>(),
            8 when underlying == typeof(long) => r => r.ReadPackedInt64().FastCast<long, T>(),
            8 => r => r.ReadPackedUInt64().FastCast<ulong, T>(),
            _ => throw new NotSupportedException($"Enum {enumType.Name} with underlying type {underlying.Name} is not supported."),
        };
    }

    // This only exists because I'm getting bogus "Fix formatting" warnings with no way to resolve them
    // This is a very weird fix for said problem
    private static TTo FastCast<TFrom, TTo>(this TFrom input) => Unsafe.As<TFrom, TTo>(ref input);
}
