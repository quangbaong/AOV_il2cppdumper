using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Il2CppDumper.Utils
{
    public sealed class ApkBinaryFile
    {
        public string Abi { get; set; } = "";
        public string Path { get; set; } = "";
        public string Source { get; set; } = "";
        public bool Packed { get; set; }
    }

    public sealed class ApkExtractionResult
    {
        public string MetadataPath { get; set; } = "";
        public List<ApkBinaryFile> Binaries { get; } = new();
    }

    /// <summary>
    /// Extracts libil2cpp.so and global-metadata.dat directly from APK/XAPK/APKS
    /// packages. AOV 1.65 APKs keep both files inside libResources.so, which is a
    /// 7z container whose solid method 0x22 is Oodle rather than standard LZMA.
    /// </summary>
    public static class ApkPackageExtractor
    {
        private static readonly byte[] SevenZipSignature = { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c };
        private static readonly uint[] CrcTable = BuildCrcTable();

        private sealed class ArchiveFile
        {
            public string Name { get; init; } = "";
            public long Size { get; init; }
            public string Crc { get; init; } = "";
            public long Offset { get; set; }
        }

        public static ApkExtractionResult Extract(string packagePath, string workRoot, string toolsRoot,
            int architectureIndex, Action<string> log)
        {
            log ??= _ => { };
            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
            {
                throw new FileNotFoundException("APK/XAPK file not found.", packagePath);
            }

            if (Directory.Exists(workRoot))
            {
                Directory.Delete(workRoot, true);
            }
            Directory.CreateDirectory(workRoot);

            string fullPath = System.IO.Path.GetFullPath(packagePath);
            var result = new ApkExtractionResult();
            List<ZipArchiveEntry> nestedApks;

            using (ZipArchive archive = ZipFile.OpenRead(fullPath))
            {
                nestedApks = archive.Entries
                    .Where(x => x.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (nestedApks.Count > 0)
                {
                    log($"XAPK/APKS container: {nestedApks.Count} APK split(s)");
                    string containerDir = System.IO.Path.Combine(workRoot, "containers");
                    Directory.CreateDirectory(containerDir);
                    for (int i = 0; i < nestedApks.Count; i++)
                    {
                        string nestedPath = System.IO.Path.Combine(containerDir, $"split_{i:D3}.apk");
                        nestedApks[i].ExtractToFile(nestedPath, true);
                        try
                        {
                            ProcessApk(nestedPath, nestedApks[i].FullName, workRoot, toolsRoot,
                                architectureIndex, result, log);
                        }
                        finally
                        {
                            TryDeleteFile(nestedPath);
                        }
                    }
                }
            }

            if (nestedApks.Count == 0)
            {
                ProcessApk(fullPath, System.IO.Path.GetFileName(fullPath), workRoot, toolsRoot,
                    architectureIndex, result, log);
            }

            if (string.IsNullOrEmpty(result.MetadataPath))
            {
                throw new InvalidDataException("No global-metadata.dat was found in the APK/XAPK.");
            }
            if (result.Binaries.Count == 0)
            {
                throw new InvalidDataException("No libil2cpp.so was found for the selected Android architecture.");
            }

            foreach (var binary in result.Binaries.OrderBy(x => x.Abi, StringComparer.Ordinal))
            {
                log($"[+] {binary.Abi}: {binary.Path} ({new FileInfo(binary.Path).Length:N0} bytes)");
            }
            log($"[+] Metadata: {result.MetadataPath} ({new FileInfo(result.MetadataPath).Length:N0} bytes)");
            return result;
        }

        private static void ProcessApk(string apkPath, string label, string workRoot, string toolsRoot,
            int architectureIndex, ApkExtractionResult result, Action<string> log)
        {
            using ZipArchive apk = ZipFile.OpenRead(apkPath);
            var entries = apk.Entries;
            log($"Scanning {label}");

            if (string.IsNullOrEmpty(result.MetadataPath))
            {
                var metadataEntry = entries.FirstOrDefault(x =>
                    !x.FullName.EndsWith("/", StringComparison.Ordinal) &&
                    x.Name.Equals("global-metadata.dat", StringComparison.OrdinalIgnoreCase));
                if (metadataEntry != null)
                {
                    string metadataPath = System.IO.Path.Combine(workRoot, "global-metadata.dat");
                    metadataEntry.ExtractToFile(metadataPath, true);
                    result.MetadataPath = metadataPath;
                    log($"[+] global-metadata.dat from {label} ({metadataEntry.Length:N0} bytes)");
                }
            }

            int binaryIndex = 0;
            foreach (var entry in entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                    !entry.Name.Equals("libil2cpp.so", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string abi = GetAbiFromEntry(entry.FullName);
                if (!IsAbiAllowed(abi, architectureIndex) ||
                    result.Binaries.Any(x => x.Abi.Equals(abi, StringComparison.OrdinalIgnoreCase) && !x.Packed))
                {
                    continue;
                }

                string target = System.IO.Path.Combine(workRoot, "binaries", abi,
                    $"libil2cpp_{binaryIndex++}.so");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
                AddBinary(result, new ApkBinaryFile
                {
                    Abi = abi,
                    Path = target,
                    Source = label,
                    Packed = false
                }, log);
            }

            int packedIndex = 0;
            foreach (var entry in entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                    !entry.Name.Equals("libResources.so", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string abi = GetAbiFromEntry(entry.FullName);
                if (!string.IsNullOrEmpty(abi) && !IsAbiAllowed(abi, architectureIndex))
                {
                    continue;
                }

                string packedArchive = System.IO.Path.Combine(workRoot, "packed",
                    $"libResources_{packedIndex++}.so");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(packedArchive)!);
                entry.ExtractToFile(packedArchive, true);
                ProcessPackedArchive(packedArchive, label, workRoot, toolsRoot, architectureIndex, result, log);
                TryDeleteFile(packedArchive);
            }
        }

        private static void ProcessPackedArchive(string archivePath, string label, string workRoot,
            string toolsRoot, int architectureIndex, ApkExtractionResult result, Action<string> log)
        {
            using FileStream stream = File.OpenRead(archivePath);
            if (stream.Length < 32)
            {
                return;
            }
            byte[] signature = new byte[SevenZipSignature.Length];
            stream.ReadExactly(signature);
            if (!signature.AsSpan().SequenceEqual(SevenZipSignature))
            {
                // It is a normal native linker library, not the AOV packed container.
                return;
            }

            log($"[*] {label}: libResources.so is a 7z/Oodle archive");
            var files = ListArchiveFiles(archivePath, toolsRoot);
            if (files.Count == 0)
            {
                log("[!] The packed resource archive did not contain a readable file table.");
                return;
            }

            var metadataEntry = files.FirstOrDefault(x =>
                System.IO.Path.GetFileName(x.Name).Equals("global-metadata.dat", StringComparison.OrdinalIgnoreCase));
            var binaryEntries = files.Where(x =>
                    System.IO.Path.GetFileName(x.Name).Equals("libil2cpp.so", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var wantedBinaries = new List<ArchiveFile>();
            foreach (var entry in binaryEntries)
            {
                string abi = GetAbiFromEntry(entry.Name);
                if (!IsAbiAllowed(abi, architectureIndex))
                {
                    continue;
                }
                if (result.Binaries.Any(x => x.Abi.Equals(abi, StringComparison.OrdinalIgnoreCase) && !x.Packed))
                {
                    continue;
                }
                entry.Offset = -1;
                wantedBinaries.Add(entry);
            }

            bool needMetadata = !string.IsNullOrEmpty(result.MetadataPath) ? false : metadataEntry != null;
            if (wantedBinaries.Count == 0 && !needMetadata)
            {
                return;
            }

            if (wantedBinaries.Count == 0)
            {
                log("[!] The packed archive contains no libil2cpp.so for the selected architecture.");
                return;
            }

            string framesDirectory = System.IO.Path.Combine(workRoot, "frames");
            Directory.CreateDirectory(framesDirectory);
            string rawStreamPath = System.IO.Path.Combine(workRoot, "libResources.raw");
            long expectedSize = files.Sum(x => x.Size);
            DecodeOodleArchive(archivePath, rawStreamPath, expectedSize, framesDirectory, toolsRoot, log);

            long offset = 0;
            foreach (var entry in files)
            {
                entry.Offset = offset;
                offset += entry.Size;
            }

            if (offset != expectedSize ||
                !string.Equals(new FileInfo(rawStreamPath).Length.ToString(CultureInfo.InvariantCulture),
                    expectedSize.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                throw new InvalidDataException("The Oodle stream size does not match the 7z file table.");
            }

            using (FileStream raw = File.OpenRead(rawStreamPath))
            {
                if (needMetadata)
                {
                    string target = System.IO.Path.Combine(workRoot, "global-metadata.dat");
                    ExtractRawFile(raw, metadataEntry!, target, true);
                    result.MetadataPath = target;
                    log($"[+] global-metadata.dat from {label} ({metadataEntry!.Size:N0} bytes)");
                }

                foreach (var entry in wantedBinaries)
                {
                    string abi = GetAbiFromEntry(entry.Name);
                    string target = System.IO.Path.Combine(workRoot, "binaries", abi,
                        $"libil2cpp_packed_{wantedBinaries.IndexOf(entry)}.so");
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                    ExtractRawFile(raw, entry, target, true);
                    AddBinary(result, new ApkBinaryFile
                    {
                        Abi = abi,
                        Path = target,
                        Source = label,
                        Packed = true
                    }, log);
                }
            }

            TryDeleteFile(rawStreamPath);
            if (Directory.Exists(framesDirectory))
            {
                try { Directory.Delete(framesDirectory, true); } catch { }
            }
        }

        private static void AddBinary(ApkExtractionResult result, ApkBinaryFile incoming, Action<string> log)
        {
            var existing = result.Binaries.FirstOrDefault(x =>
                x.Abi.Equals(incoming.Abi, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                result.Binaries.Add(incoming);
                return;
            }

            if (existing.Packed && !incoming.Packed)
            {
                TryDeleteFile(existing.Path);
                result.Binaries.Remove(existing);
                result.Binaries.Add(incoming);
                log($"[+] {incoming.Abi}: using direct libil2cpp.so instead of packed copy");
                return;
            }

            TryDeleteFile(incoming.Path);
            if (!existing.Packed && incoming.Packed)
            {
                log($"[*] {incoming.Abi}: direct libil2cpp.so already found; skipping packed copy");
            }
        }

        private static void DecodeOodleArchive(string archivePath, string rawStreamPath, long expectedSize,
            string framesDirectory, string toolsRoot, Action<string> log)
        {
            string unoodle = FindUnoodle(toolsRoot);
            using FileStream input = File.OpenRead(archivePath);
            byte[] startHeader = new byte[32];
            input.ReadExactly(startHeader);
            if (!startHeader.AsSpan(0, SevenZipSignature.Length).SequenceEqual(SevenZipSignature))
            {
                throw new InvalidDataException("Not a 7z archive.");
            }

            ulong nextHeaderOffset = BinaryPrimitives.ReadUInt64LittleEndian(startHeader.AsSpan(12, 8));
            ulong nextHeaderSize = BinaryPrimitives.ReadUInt64LittleEndian(startHeader.AsSpan(20, 8));
            long packStart = 32;
            long packEnd = packStart + (long)nextHeaderOffset;
            if (nextHeaderOffset > (ulong)input.Length || packEnd > input.Length ||
                (long)nextHeaderSize > input.Length - packEnd)
            {
                throw new InvalidDataException("The libResources.so 7z header is corrupt.");
            }

            var frames = new List<(long Offset, uint Size, uint Compressed)>();
            long position = packStart;
            while (position + 12 <= packEnd)
            {
                input.Position = position;
                byte[] header = new byte[12];
                input.ReadExactly(header);
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
                uint reserved = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
                uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));
                if (size == 0 || compressed == 0 || position + 12 + compressed > packEnd)
                {
                    break;
                }
                input.Position = position + 12;
                int codec = input.ReadByte();
                if (codec != 0x8c)
                {
                    break;
                }
                frames.Add((position, size, compressed));
                position += 12 + compressed;
            }

            if (frames.Count == 0)
            {
                throw new InvalidDataException("No Oodle frames were found in libResources.so.");
            }
            long total = frames.Sum(x => (long)x.Size);
            if (total != expectedSize)
            {
                throw new InvalidDataException($"Oodle frame table covers {total:N0} bytes, expected {expectedSize:N0}.");
            }

            log($"[*] Decoding {frames.Count} Oodle frame(s), {total:N0} bytes...");
            Directory.CreateDirectory(framesDirectory);
            using (FileStream raw = new FileStream(rawStreamPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    var frame = frames[i];
                    string frameInput = System.IO.Path.Combine(framesDirectory, $"frame_{i}.oodle");
                    string frameOutput = System.IO.Path.Combine(framesDirectory, $"frame_{i}.raw");
                    CopyRange(input, frame.Offset + 12, frame.Compressed, frameInput);
                    RunUnoodle(unoodle, frameInput, frameOutput, frame.Size);
                    using (FileStream decoded = File.OpenRead(frameOutput))
                    {
                        if (decoded.Length != frame.Size)
                        {
                            throw new InvalidDataException($"Oodle frame {i} decoded to {decoded.Length}, expected {frame.Size}.");
                        }
                        decoded.CopyTo(raw);
                    }
                    TryDeleteFile(frameInput);
                    TryDeleteFile(frameOutput);
                }
            }
            log($"[+] Oodle decode complete: {new FileInfo(rawStreamPath).Length:N0} bytes");
        }

        private static List<ArchiveFile> ListArchiveFiles(string archivePath, string toolsRoot)
        {
            string sevenZip = FindSevenZip(toolsRoot);
            var psi = new ProcessStartInfo
            {
                FileName = sevenZip,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("l");
            psi.ArgumentList.Add("-slt");
            psi.ArgumentList.Add("-ba");
            psi.ArgumentList.Add("-sccUTF-8");
            psi.ArgumentList.Add(archivePath);

            using var process = Process.Start(psi) ??
                throw new InvalidOperationException("Could not start 7z.exe.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000))
            {
                try { process.Kill(true); } catch { }
                throw new TimeoutException("7z.exe timed out while reading libResources.so.");
            }
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException($"7z could not list libResources.so: {stderr.Trim()}");
            }

            var files = new List<ArchiveFile>();
            foreach (string block in stdout.Replace("\r\n", "\n", StringComparison.Ordinal)
                         .Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.IndexOf(" = ", StringComparison.Ordinal);
                    if (separator > 0)
                    {
                        fields[line[..separator]] = line[(separator + 3)..];
                    }
                }
                if (!fields.TryGetValue("Path", out string name) ||
                    !fields.TryGetValue("Size", out string sizeText) ||
                    !long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long size))
                {
                    continue;
                }
                if (fields.TryGetValue("Attributes", out string attributes) &&
                    attributes.StartsWith("D", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (fields.TryGetValue("Encrypted", out string encrypted) &&
                    encrypted.Equals("+", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The packed resource archive is encrypted with a password.");
                }
                fields.TryGetValue("CRC", out string crc);
                if (size == 0)
                {
                    continue;
                }
                files.Add(new ArchiveFile { Name = name, Size = size, Crc = crc?.Trim() ?? "" });
            }
            return files;
        }

        private static void ExtractRawFile(FileStream raw, ArchiveFile entry, string target, bool verifyCrc)
        {
            using FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            raw.Position = entry.Offset;
            byte[] buffer = new byte[1024 * 1024];
            long remaining = entry.Size;
            uint crc = 0xFFFFFFFFu;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = raw.Read(buffer, 0, toRead);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of the decoded Oodle stream.");
                }
                output.Write(buffer, 0, read);
                crc = UpdateCrc(crc, buffer, read);
                remaining -= read;
            }
            crc ^= 0xFFFFFFFFu;
            if (verifyCrc && !string.IsNullOrEmpty(entry.Crc))
            {
                uint expected = uint.Parse(entry.Crc, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (crc != expected)
                {
                    throw new InvalidDataException($"CRC mismatch for {entry.Name}.");
                }
            }
        }

        private static void CopyRange(FileStream source, long offset, long length, string target)
        {
            source.Position = offset;
            using FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            byte[] buffer = new byte[1024 * 1024];
            long remaining = length;
            while (remaining > 0)
            {
                int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of libResources.so.");
                }
                output.Write(buffer, 0, read);
                remaining -= read;
            }
        }

        private static void RunUnoodle(string executable, string input, string output, uint uncompressedSize)
        {
            var psi = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add(input);
            psi.ArgumentList.Add(output);
            psi.ArgumentList.Add(uncompressedSize.ToString(CultureInfo.InvariantCulture));
            using var process = Process.Start(psi) ??
                throw new InvalidOperationException("Could not start unoodle.exe.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(300000))
            {
                try { process.Kill(true); } catch { }
                throw new TimeoutException("unoodle.exe timed out while decoding an Oodle frame.");
            }
            string stderr = stderrTask.GetAwaiter().GetResult();
            stdoutTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException($"Oodle decode failed (exit {process.ExitCode}): {stderr.Trim()}");
            }
        }

        private static string FindUnoodle(string toolsRoot)
        {
            string path = System.IO.Path.Combine(toolsRoot, "unoodle.exe");
            if (File.Exists(path))
            {
                return path;
            }
            throw new FileNotFoundException("Missing tools/unoodle.exe. Keep the tools folder beside Il2CppDumper GUI.exe.", path);
        }

        private static string FindSevenZip(string toolsRoot)
        {
            string path = System.IO.Path.Combine(toolsRoot, "7zip", "7z.exe");
            if (File.Exists(path))
            {
                return path;
            }
            foreach (string root in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                     })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string installed = System.IO.Path.Combine(root, "7-Zip", "7z.exe");
                if (File.Exists(installed)) return installed;
            }
            throw new FileNotFoundException("Missing tools/7zip/7z.exe. Keep the tools folder beside Il2CppDumper GUI.exe.", path);
        }

        private static string NormalizeAbi(string abi)
        {
            switch ((abi ?? "").Trim().ToLowerInvariant())
            {
                case "arm64-v8a":
                case "arm64_v8a":
                    return "arm64-v8a";
                case "armeabi-v7a":
                case "armeabi_v7a":
                    return "armeabi-v7a";
                case "x86_64":
                case "x86-64":
                    return "x86_64";
                case "x86":
                    return "x86";
                default:
                    return (abi ?? "").Trim();
            }
        }

        private static string GetAbiFromEntry(string entryName)
        {
            string[] parts = entryName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return "";
            }
            if (parts.Length >= 2)
            {
                return NormalizeAbi(parts[parts.Length - 2]);
            }
            return "";
        }

        private static bool IsAbiAllowed(string abi, int architectureIndex)
        {
            if (architectureIndex == 0)
            {
                return !string.IsNullOrEmpty(abi);
            }
            string normalized = NormalizeAbi(abi);
            return architectureIndex switch
            {
                1 => normalized == "arm64-v8a",
                2 => normalized == "armeabi-v7a",
                3 => normalized == "x86_64",
                4 => normalized == "x86",
                _ => true
            };
        }

        private static uint UpdateCrc(uint crc, byte[] buffer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                crc = CrcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                }
                table[i] = value;
            }
            return table;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best effort for temporary files.
            }
        }
    }
}
