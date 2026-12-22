namespace SegaGenisius.GenisiusEngine.Compression;

/// <summary>
/// LZ77 compression/decompression for Sega Genisius games.
/// Genisius games use a variant of LZ77 with a custom dictionary.
/// </summary>
public static class GenisiusLz77
{
    /// <summary>
    /// Decompresses LZ77-compressed data from a Genisius game.
    /// Format: Each block starts with a control byte.
    /// If bit 7 is set: literal byte follows
    /// If bit 7 is clear: 2-byte length/distance pair follows
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> input, int maxOutputSize = 0x100000)
    {
        var output = new System.Collections.Generic.List<byte>(maxOutputSize);
        int inputPos = 0;

        while (inputPos < input.Length && output.Count < maxOutputSize)
        {
            byte control = input[inputPos++];

            for (int bit = 0; bit < 8; bit++)
            {
                if (output.Count >= maxOutputSize)
                    break;

                if ((control & (1 << bit)) != 0)
                {
                    // Literal byte
                    if (inputPos >= input.Length)
                        break;
                    output.Add(input[inputPos++]);
                }
                else
                {
                    // Length/distance pair
                    if (inputPos + 1 >= input.Length)
                        break;

                    byte lenDist = input[inputPos++];
                    byte dist = input[inputPos++];

                    int length = (lenDist >> 4) + 3;
                    int distance = (((lenDist & 0x0F) << 8) | dist) + 1;

                    if (distance > output.Count)
                        throw new InvalidDataException("Invalid LZ77 back-reference.");

                    // Copy from output buffer
                    for (int i = 0; i < length && output.Count < maxOutputSize; i++)
                    {
                        byte b = output[output.Count - distance];
                        output.Add(b);
                    }
                }
            }
        }

        return output.ToArray();
    }

    /// <summary>
    /// Decompresses RLE-compressed data (used for some tile data).
    /// Format: Count byte followed by repeated value.
    /// If count bit 7 is set: next byte is the repeat count (minus 1)
    /// If count bit 7 is clear: next byte is a literal
    /// </summary>
    public static byte[] DecompressRle(ReadOnlySpan<byte> input, int maxOutputSize = 0x100000)
    {
        var output = new System.Collections.Generic.List<byte>(maxOutputSize);

        while (input.Length > 0 && output.Count < maxOutputSize)
        {
            byte header = input[0];
            input = input[1..];

            if ((header & 0x80) == 0)
            {
                // Literal byte
                if (input.Length > 0)
                {
                    output.Add(input[0]);
                    input = input[1..];
                }
            }
            else
            {
                // Repeat byte
                int repeatCount = (header & 0x7F) + 3;
                if (input.Length > 0)
                {
                    byte value = input[0];
                    input = input[1..];

                    for (int i = 0; i < repeatCount && output.Count < maxOutputSize; i++)
                        output.Add(value);
                }
            }
        }

        return output.ToArray();
    }
}
