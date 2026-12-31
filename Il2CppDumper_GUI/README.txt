# Il2CppDumper GUI — BaoNguyen

Copyright © 2026 BaoNguyen (AOV customization and distribution).

Open Il2CppDumper GUI.exe directly. The Windows x64 runtime is bundled; no separate
.NET installation or terminal command is needed. Keep config.json and the import
scripts next to the executable. Keep the tools folder next to the executable too:
it contains 7-Zip and unoodle.exe for unpacking libResources.so inside AOV APKs.

The GUI now uses a left sidebar (Dump / Cài đặt / Giới thiệu) with Vietnamese
labels. The two registration fields live in the collapsed "Tùy chọn thủ công"
section inside the input card.

Direct Android package dump (recommended): select an .apk, .xapk, .apks or .apkm
file in the Binary / APK field, choose the output folder and press Bắt đầu Dump.
The GUI scans the APK (including split APKs inside XAPK/APKS), extracts
libil2cpp.so and global-metadata.dat, and dumps automatically. No LDPlayer, ADB or
root is needed. The Android arch selector defaults to Tất cả ABI (all ABIs).
When an APK/XAPK is selected, the global-metadata.dat field and the manual
CodeRegistration options are hidden because metadata comes from the package;
they appear only for manual libil2cpp.so dumping.

Manual dump: select the decoded libil2cpp.so, metadata file and output folder,
then Bắt đầu Dump, as before. The AOV metadata header is decoded by the GUI
automatically. Encrypted .rodata sections still need to be captured from the
running game first; for AOV 1.65 the GUI reports RGCTX tables it cannot read and
continues the dump.

The GUI retains MetadataOffset annotations for malformed default-value blobs and
reports the unresolved count in the log. Values are not guessed. DummyDll files
are inspection stubs; native code remains in libil2cpp.so.

Upstream credits retained: Perfare (Il2CppDumper), AndnixSH (GUI), djkaty, T5ive.
https://github.com/Perfare/Il2CppDumper
https://github.com/AndnixSH/Il2CppDumper-GUI
AOV source base: https://github.com/quangbaong/Il2CppDumper_GUI_AOV
Bundle tools: 7-Zip (LGPL/BSD, see tools/7zip/License.txt) and unoodle built from
oozextract 0.5.8 (MIT, see tools/unoodle.LICENSE.txt).
See ../Source for the complete project; run ../build.cmd to build the EXE.
