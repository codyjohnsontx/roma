using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Roma.Core.Days;

/// <summary>Name-based GUIDs (UUID version 5, RFC 9562): the same namespace and name always give the same GUID.</summary>
public static class NameBasedGuid
{
    /// <summary>The namespace for routine check ids. Never change it: stored rows depend on it.</summary>
    public static readonly Guid RoutineCheckNamespace = new("5f0b6a3e-2c1d-4e8a-9b7f-3d6c1a2e4b90");

    /// <summary>The namespace for time entry ids. Never change it: stored rows depend on it.</summary>
    public static readonly Guid TimeEntryNamespace = new("b1d6c0f4-7a35-4c52-8e19-60f2a9d47c38");

    public static Guid ForRoutineCheck(Guid routineItemId, DateOnly day) =>
        Create(RoutineCheckNamespace, string.Create(CultureInfo.InvariantCulture, $"{routineItemId:D}/{day:yyyy-MM-dd}"));

    /// <summary>One id per phase of a timer, so logging the same phase again makes the same row.</summary>
    public static Guid ForTimeEntry(Guid timerRunId, int phaseIndex) =>
        Create(TimeEntryNamespace, string.Create(CultureInfo.InvariantCulture, $"{timerRunId:D}/{phaseIndex}"));

    public static Guid Create(Guid namespaceId, string name)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[16 + nameBytes.Length];
        namespaceId.TryWriteBytes(input, bigEndian: true, out _);
        nameBytes.CopyTo(input, 16);

        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(input, hash);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
