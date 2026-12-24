using System.Buffers.Binary;
using System.Reflection;
using System.Text;

namespace BeeClient;

/// <summary>
/// Port of the white-box AES-256-CTR routine (aes_whitebox_encrypt_ctr) used by the
/// Android client to build the anti-tamper "kbox" query parameter.
/// Tables were extracted from libcryptbox.so (Tyboxes, MBL, TboxesLast).
/// </summary>
internal static class Kbox
{
    private const int Rounds = 13; // AES-256 Nr-1
    private static readonly uint[] Ty = new uint[Rounds * 16 * 256];
    private static readonly uint[] Mb = new uint[Rounds * 16 * 256];
    private static readonly byte[] Tl = new byte[16 * 256];

    static Kbox()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("BeeClient.wb_tables.bin")
                      ?? throw new InvalidOperationException("missing wb_tables.bin");
        var buf = new byte[430080];
        int off = 0;
        while (off < buf.Length)
        {
            int n = s.Read(buf, off, buf.Length - off);
            if (n <= 0) break;
            off += n;
        }
        const int tyLen = 13 * 16 * 256 * 4; // 0x34000
        for (int i = 0; i < Ty.Length; i++)
            Ty[i] = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(i * 4, 4));
        int mbBase = tyLen;
        for (int i = 0; i < Mb.Length; i++)
            Mb[i] = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(mbBase + i * 4, 4));
        int tlBase = tyLen * 2;
        Array.Copy(buf, tlBase, Tl, 0, Tl.Length);
    }

    private static void ShiftRows(byte[] s)
    {
        // same order as the C implementation
        int[] map = { 0, 5, 10, 15, 4, 9, 14, 3, 8, 13, 2, 7, 12, 1, 6, 11 };
        Span<byte> t = stackalloc byte[16];
        for (int i = 0; i < 16; i++) t[i] = s[map[i]];
        for (int i = 0; i < 16; i++) s[i] = t[i];
    }

    private static void Combine(uint aa, uint bb, uint cc, uint dd, byte[] o, int off)
    {
        uint x0, x1, x2, x3;
        x0 = ((aa >> 28) & 0xf) ^ ((bb >> 28) & 0xf);
        x1 = ((cc >> 28) & 0xf) ^ ((dd >> 28) & 0xf);
        x2 = ((aa >> 24) & 0xf) ^ ((bb >> 24) & 0xf);
        x3 = ((cc >> 24) & 0xf) ^ ((dd >> 24) & 0xf);
        o[off] = (byte)(((x0 ^ x1) << 4) | (x2 ^ x3));

        x0 = ((aa >> 20) & 0xf) ^ ((bb >> 20) & 0xf);
        x1 = ((cc >> 20) & 0xf) ^ ((dd >> 20) & 0xf);
        x2 = ((aa >> 16) & 0xf) ^ ((bb >> 16) & 0xf);
        x3 = ((cc >> 16) & 0xf) ^ ((dd >> 16) & 0xf);
        o[off + 1] = (byte)(((x0 ^ x1) << 4) | (x2 ^ x3));

        x0 = ((aa >> 12) & 0xf) ^ ((bb >> 12) & 0xf);
        x1 = ((cc >> 12) & 0xf) ^ ((dd >> 12) & 0xf);
        x2 = ((aa >> 8) & 0xf) ^ ((bb >> 8) & 0xf);
        x3 = ((cc >> 8) & 0xf) ^ ((dd >> 8) & 0xf);
        o[off + 2] = (byte)(((x0 ^ x1) << 4) | (x2 ^ x3));

        x0 = ((aa >> 4) & 0xf) ^ ((bb >> 4) & 0xf);
        x1 = ((cc >> 4) & 0xf) ^ ((dd >> 4) & 0xf);
        x2 = (aa & 0xf) ^ (bb & 0xf);
        x3 = (cc & 0xf) ^ (dd & 0xf);
        o[off + 3] = (byte)(((x0 ^ x1) << 4) | (x2 ^ x3));
    }

    private static void Cipher(byte[] state)
    {
        for (int r = 0; r < Rounds; r++)
        {
            ShiftRows(state);
            for (int j = 0; j < 4; j++)
            {
                int idx = (r * 16 + j * 4) * 256;
                uint aa = Ty[idx + state[j * 4 + 0]];
                uint bb = Ty[idx + 256 + state[j * 4 + 1]];
                uint cc = Ty[idx + 512 + state[j * 4 + 2]];
                uint dd = Ty[idx + 768 + state[j * 4 + 3]];
                Combine(aa, bb, cc, dd, state, j * 4);

                aa = Mb[idx + state[j * 4 + 0]];
                bb = Mb[idx + 256 + state[j * 4 + 1]];
                cc = Mb[idx + 512 + state[j * 4 + 2]];
                dd = Mb[idx + 768 + state[j * 4 + 3]];
                Combine(aa, bb, cc, dd, state, j * 4);
            }
        }
        ShiftRows(state);
        for (int i = 0; i < 16; i++) state[i] = Tl[i * 256 + state[i]];
    }

    private static byte[] EncryptCtr(byte[] nonce, byte[] data, int len)
    {
        var counter = new byte[16];
        var buf = new byte[16];
        var output = new byte[len];
        Array.Copy(nonce, counter, 16);
        for (int i = 0; i < len; i++)
        {
            if ((i & 0xf) == 0)
            {
                Array.Copy(counter, buf, 16);
                Cipher(buf);
                for (int j = 15; j >= 0; j--)
                {
                    counter[j]++;
                    if (counter[j] != 0) break;
                }
            }
            output[i] = (byte)(data[i] ^ buf[i & 0xf]);
        }
        return output;
    }

    public static string Compute(string deviceId, long tMillis)
    {
        var nonce = Encoding.UTF8.GetBytes(tMillis.ToString() + "000");
        var data = Encoding.UTF8.GetBytes(deviceId);
        var outBytes = EncryptCtr(nonce, data, data.Length);
        return Convert.ToBase64String(outBytes);
    }

    public static byte[] EncryptCtrForTest(byte[] nonce, byte[] data)
    {
        return EncryptCtr(nonce, data, data.Length);
    }
}
