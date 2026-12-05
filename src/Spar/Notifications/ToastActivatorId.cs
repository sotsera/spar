// This file is compiled into Spar and, linked, into Spar.Generator (netstandard2.0), whose copy the package steps use, so
// the running app and every package name the same COM class. Keep it to APIs both targets have.
using System;
using System.Security.Cryptography;
using System.Text;

namespace Spar;

/// <summary>
/// The CLSID of an app's toast activator on Windows (decision "The registration spike's proposals", item 2): a
/// name-based UUID (RFC 9562, version 5, SHA-1) of the app id in a namespace of Spar's own, so the bare executable, the
/// MSIX and the MSI of every version agree without storing it, and a Development build, whose id differs, gets its own.
/// </summary>
internal static class ToastActivatorId
{
    /// <summary>The argument the activator's registration starts the executable with, in every package.</summary>
    public const string Argument = "-ToastActivated";

    /// <summary>Spar's namespace for these names; never changed, or every installed app's activator would move.</summary>
    private static readonly Guid Namespace = new("44e7ba59-dec7-48fd-bbd2-d01e5c8d5747");

    public static Guid For(string appId) => NameBased(Namespace, appId);

    /// <summary>RFC 9562's version 5 UUID of <paramref name="name"/> in <paramref name="space"/>.</summary>
    internal static Guid NameBased(Guid space, string name)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var spaceBytes = BigEndian(space.ToByteArray());
        var input = new byte[spaceBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(spaceBytes, 0, input, 0, spaceBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, input, spaceBytes.Length, nameBytes.Length);

        byte[] hash;
        using (var sha1 = SHA1.Create())
        {
            hash = sha1.ComputeHash(input);
        }

        var bytes = new byte[16];
        Buffer.BlockCopy(hash, 0, bytes, 0, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(BigEndian(bytes));
    }

    /// <summary>
    /// Swaps a GUID's first three fields between .NET's byte order (little-endian) and the RFC's (big-endian); its own
    /// inverse.
    /// </summary>
    private static byte[] BigEndian(byte[] bytes)
    {
        Array.Reverse(bytes, 0, 4);
        Array.Reverse(bytes, 4, 2);
        Array.Reverse(bytes, 6, 2);
        return bytes;
    }
}
