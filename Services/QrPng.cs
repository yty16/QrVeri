using System.IO.Compression;
using Net.Codecrete.QrCodeGenerator;

namespace QrVeri.Services;

public static class QrPng
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Render(string text, int scale = 6, int border = 4)
    {
        var code = QrCode.EncodeText(text, QrCode.Ecc.Medium);
        var modules = code.Size + border * 2;
        var width = modules * scale;
        var raw = new byte[width * width + width];

        for (var y = 0; y < width; y++)
        {
            var moduleY = y / scale - border;
            var rowStart = y * (width + 1);
            raw[rowStart] = 0;
            for (var x = 0; x < width; x++)
            {
                var moduleX = x / scale - border;
                var dark = moduleX >= 0 && moduleY >= 0 && moduleX < code.Size && moduleY < code.Size && code.GetModule(moduleX, moduleY);
                raw[rowStart + 1 + x] = dark ? (byte)0 : (byte)255;
            }
        }

        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteUInt32(header, 0, (uint)width);
        WriteUInt32(header, 4, (uint)width);
        header[8] = 8;
        header[9] = 0;
        WriteChunk(output, "IHDR", header);

        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            {
                zlib.Write(raw);
            }
            WriteChunk(output, "IDAT", compressed.ToArray());
        }

        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        var length = new byte[4];
        WriteUInt32(length, 0, (uint)data.Length);
        stream.Write(length);
        stream.Write(typeBytes);
        stream.Write(data);
        var crcInput = new byte[typeBytes.Length + data.Length];
        Buffer.BlockCopy(typeBytes, 0, crcInput, 0, typeBytes.Length);
        Buffer.BlockCopy(data, 0, crcInput, typeBytes.Length, data.Length);
        var crc = new byte[4];
        WriteUInt32(crc, 0, Crc32(crcInput));
        stream.Write(crc);
    }

    private static void WriteUInt32(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[i] = c;
        }
        return table;
    }
}
