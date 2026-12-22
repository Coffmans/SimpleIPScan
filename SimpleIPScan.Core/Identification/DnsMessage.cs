using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace SimpleIPScan.Core.Identification;

internal enum DnsType
{
    A = 1,
    Ptr = 12,
    Txt = 16,
    Srv = 33,
}

/// <param name="Name">The parts of the name. A part can contain dots.</param>
/// <param name="Target">The name that a PTR or SRV record points to.</param>
/// <param name="Texts">The contents of a TXT record.</param>
internal sealed record DnsRecord(
    string[] Name, DnsType Type, string[] Target, IPAddress? Address, IReadOnlyList<string> Texts);

/// <summary>The little of the DNS message format that mDNS needs.</summary>
internal static class DnsMessage
{
    public static byte[] CreatePtrQuestion(IReadOnlyCollection<string> names)
    {
        using var message = new MemoryStream();
        message.Write([0, 0, 0, 0, 0, (byte)names.Count, 0, 0, 0, 0, 0, 0]);
        foreach (var name in names)
        {
            foreach (var part in name.Split('.'))
            {
                message.WriteByte((byte)part.Length);
                message.Write(Encoding.ASCII.GetBytes(part));
            }

            message.Write([0, 0, (byte)DnsType.Ptr, 0, 1]);
        }

        return message.ToArray();
    }

    /// <summary>Reads the records of a reply. Stops at the first part that makes no sense.</summary>
    public static List<DnsRecord> ReadRecords(ReadOnlySpan<byte> message)
    {
        var records = new List<DnsRecord>();
        if (message.Length < 12 || (message[2] & 0x80) == 0)
        {
            return records;
        }

        int Count(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

        var position = 12;
        for (var left = Count(message, 4); left > 0; left--)
        {
            if (!TryReadName(message, ref position, out _))
            {
                return records;
            }

            position += 4;
        }

        for (var left = Count(message, 6) + Count(message, 8) + Count(message, 10); left > 0; left--)
        {
            if (!TryReadName(message, ref position, out var name) || position + 10 > message.Length)
            {
                break;
            }

            var type = (DnsType)Count(message, position);
            var length = Count(message, position + 8);
            var start = position + 10;
            position = start + length;
            if (position > message.Length)
            {
                break;
            }

            var target = Array.Empty<string>();
            IPAddress? address = null;
            var texts = new List<string>();
            switch (type)
            {
                case DnsType.A when length == 4:
                    address = new IPAddress(message.Slice(start, 4));
                    break;

                case DnsType.Ptr:
                    TryReadName(message, ref start, out target);
                    break;

                case DnsType.Srv when length > 6:
                    start += 6;
                    TryReadName(message, ref start, out target);
                    break;

                case DnsType.Txt:
                    while (start < position && start + 1 + message[start] <= position)
                    {
                        texts.Add(Encoding.UTF8.GetString(message.Slice(start + 1, message[start])));
                        start += 1 + message[start];
                    }

                    break;
            }

            records.Add(new DnsRecord(name, type, target, address, texts));
        }

        return records;
    }

    private static bool TryReadName(ReadOnlySpan<byte> message, ref int position, out string[] name)
    {
        name = [];
        var parts = new List<string>();
        var current = position;
        var jumped = false;

        // A name can continue elsewhere in the message. The limit stops names that go in circles.
        for (var steps = 0; steps < 128 && current < message.Length; steps++)
        {
            var length = message[current];
            if (length == 0)
            {
                position = jumped ? position : current + 1;
                name = parts.ToArray();
                return true;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (current + 1 >= message.Length)
                {
                    return false;
                }

                if (!jumped)
                {
                    position = current + 2;
                    jumped = true;
                }

                current = ((length & 0x3F) << 8) | message[current + 1];
                continue;
            }

            if (length > 63 || current + 1 + length > message.Length)
            {
                return false;
            }

            parts.Add(Encoding.UTF8.GetString(message.Slice(current + 1, length)));
            current += 1 + length;
        }

        return false;
    }
}
