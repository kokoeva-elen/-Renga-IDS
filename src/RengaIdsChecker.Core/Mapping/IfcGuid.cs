namespace RengaIdsChecker.Core.Mapping;

/// <summary>
/// Сжатая форма GUID в IFC (22 символа, алфавит 0-9A-Za-z_$). Порядок байтов — как у Guid.ToString("N")
/// (совпадает с ifcopenshell.guid.compress / expand).
/// </summary>
public static class IfcGuid
{
    private const string Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

    public static string Compress(Guid guid)
    {
        var hex = guid.ToString("N");
        var bytes = Convert.FromHexString(hex); // «как пишется» — big-endian по строке
        var result = new char[22];
        // Первые 2 символа кодируют 1-й байт (8 бит → 2 символа по 6 бит, старшие 4 бита первого символа нулевые).
        var n = (uint)bytes[0];
        result[0] = Chars[(int)(n >> 6) & 0x3F];
        result[1] = Chars[(int)n & 0x3F];
        for (var i = 0; i < 5; i++)
        {
            var v = ((uint)bytes[1 + (i * 3)] << 16) | ((uint)bytes[2 + (i * 3)] << 8) | bytes[3 + (i * 3)];
            result[2 + (i * 4)] = Chars[(int)(v >> 18) & 0x3F];
            result[3 + (i * 4)] = Chars[(int)(v >> 12) & 0x3F];
            result[4 + (i * 4)] = Chars[(int)(v >> 6) & 0x3F];
            result[5 + (i * 4)] = Chars[(int)v & 0x3F];
        }

        return new string(result);
    }

    public static bool TryExpand(string ifcGuid, out Guid guid)
    {
        guid = Guid.Empty;
        if (ifcGuid is null || ifcGuid.Length != 22)
        {
            return false;
        }

        var bytes = new byte[16];
        if (!TryValue(ifcGuid, 0, 2, out var first))
        {
            return false;
        }

        bytes[0] = (byte)first;
        for (var i = 0; i < 5; i++)
        {
            if (!TryValue(ifcGuid, 2 + (i * 4), 4, out var v))
            {
                return false;
            }

            bytes[1 + (i * 3)] = (byte)(v >> 16);
            bytes[2 + (i * 3)] = (byte)(v >> 8);
            bytes[3 + (i * 3)] = (byte)v;
        }

        guid = Guid.ParseExact(Convert.ToHexString(bytes), "N");
        return true;
    }

    private static bool TryValue(string s, int start, int len, out uint value)
    {
        value = 0;
        for (var i = start; i < start + len; i++)
        {
            var idx = Chars.IndexOf(s[i], StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            value = (value << 6) | (uint)idx;
        }

        return true;
    }
}
