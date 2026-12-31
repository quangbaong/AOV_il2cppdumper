using System;
using System.Collections.Generic;

namespace Il2CppDumper
{
    public static class MetadataDeobfuscator
    {
        private const uint ObfuscatedMagic = 0xEAB11BAF;
        private const uint StandardMagic = 0xFAB11BAF;
        private const uint ExpectedVersion = 29;
        private const uint XorKey = 0x00A8C72D;
        private const int HeaderLength = 0x100;

        // AOV changed the field permutation and the arithmetic used for the 24
        // encrypted (offset, size) pairs in 1.65. This is the layout used by
        // current Android and iOS builds. Pair indices are relative to the
        // offset/size pairs that start at header dword 2.
        private static readonly int[] CurrentPairOrder =
        {
            3, 1, 7, 5, 9, 2, 4, 6, 8, 10, 11, 23, 22, 21, 20, 0,
            13, 17, 15, 19, 16, 14, 12, 18
        };

        // Older ACE/AOV metadata used a different permutation. Keep it as a
        // fallback so APKs from before the 1.65 header change remain usable.
        private static readonly int[] LegacyPairOrder =
        {
            1, 3, 5, 7, 9, 2, 4, 6, 8, 10, 0, 23, 22, 21, 20, 11,
            13, 15, 17, 19, 12, 14, 16, 18
        };

        public static bool IsObfuscatedMagic(uint magic) => magic == ObfuscatedMagic;

        public static bool TryDeobfuscateV29Header(byte[] data)
        {
            if (data == null || data.Length < HeaderLength)
            {
                return false;
            }

            if (BitConverter.ToUInt32(data, 0) != ObfuscatedMagic ||
                BitConverter.ToUInt32(data, 4) != ExpectedVersion)
            {
                return false;
            }

            uint[] input = new uint[64];
            for (int i = 0; i < input.Length; i++)
            {
                input[i] = BitConverter.ToUInt32(data, i * 4);
            }

            // 1.65+ format: (input - 5g/11g) XOR (key + g/3g), current field order.
            uint[] current = DecodeHeader(input, CurrentPairOrder, 5, 11, 1, 3);
            bool currentValid = IsPlausibleHeader(current, data.Length, out long currentScore);

            // Pre-1.65 format: (input - 3g/7g) XOR (key + g/2g), legacy field order.
            uint[] legacy = DecodeHeader(input, LegacyPairOrder, 3, 7, 1, 2);
            bool legacyValid = IsPlausibleHeader(legacy, data.Length, out long legacyScore);

            uint[] chosen;
            if (currentValid && (!legacyValid || currentScore <= legacyScore))
            {
                chosen = current;
            }
            else if (legacyValid)
            {
                chosen = legacy;
            }
            else
            {
                return false;
            }

            chosen[0] = StandardMagic;
            for (int i = 0; i < chosen.Length; i++)
            {
                byte[] bytes = BitConverter.GetBytes(chosen[i]);
                Buffer.BlockCopy(bytes, 0, data, i * 4, 4);
            }
            return true;
        }

        public static bool DeobfuscateMetadata(byte[] data)
        {
            return TryDeobfuscateV29Header(data);
        }

        private static uint[] DecodeHeader(uint[] input, int[] pairOrder, int subEvenFactor,
            int subOddFactor, int xorEvenFactor, int xorOddFactor)
        {
            uint[] output = new uint[64];
            output[0] = input[0];
            output[1] = input[1];
            for (int i = 50; i < 64; i++)
            {
                output[i] = input[i];
            }

            for (int g = 0; g < 24; g++)
            {
                int inputEven = 2 + (2 * g);
                int outputEven = 2 + (2 * pairOrder[g]);
                output[outputEven] = ((input[inputEven] - (uint)(subEvenFactor * g)) ^
                    (XorKey + (uint)(xorEvenFactor * g)));
                output[outputEven + 1] = ((input[inputEven + 1] - (uint)(subOddFactor * g)) ^
                    (XorKey + (uint)(xorOddFactor * g)));
            }
            return output;
        }

        private static bool IsPlausibleHeader(uint[] header, int fileLength, out long score)
        {
            score = long.MaxValue;
            var sections = new List<(uint Offset, uint Size)>();
            for (int pair = 0; pair < 31; pair++)
            {
                uint offset = header[2 + (2 * pair)];
                uint size = header[3 + (2 * pair)];
                if (size == 0)
                {
                    continue;
                }
                if (offset < HeaderLength || offset > (uint)fileLength ||
                    size > (uint)fileLength - offset)
                {
                    return false;
                }
                sections.Add((offset, size));
            }
            if (sections.Count < 8)
            {
                return false;
            }

            sections.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            if (sections[0].Offset > 0x110)
            {
                return false;
            }

            long penalty = 0;
            long cursor = sections[0].Offset;
            foreach (var section in sections)
            {
                penalty += Math.Abs((long)section.Offset - cursor);
                cursor = Math.Max(cursor, (long)section.Offset + section.Size);
            }

            // Real metadata tables are laid back-to-back (at most a few alignment
            // bytes apart) and end at/near EOF. A wrong XOR/permutation produces
            // overlapping/gapped sections and is rejected here.
            if (cursor < fileLength - 0x1000)
            {
                return false;
            }
            penalty += Math.Abs(cursor - fileLength);
            if (penalty > 0x4000)
            {
                return false;
            }

            score = penalty;
            return true;
        }
    }
}
