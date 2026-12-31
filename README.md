# Il2CppDumper GUI — BaoNguyen

## Chạy bản có sẵn

Mở **Start_Dumper.bat** hoặc **Il2CppDumper_GUI\Il2CppDumper GUI.exe**.
Runtime .NET 8 đã tích hợp, không cần cài .NET để chạy GUI.

Giao diện mới dùng sidebar **Dump / Cài đặt / Giới thiệu**; các nhãn và hộp thoại chọn file đã được Việt hoá.

Giữ thư mục `Il2CppDumper_GUI\tools` cạnh EXE: thư mục này chứa 7-Zip và `unoodle.exe` dùng để bóc `libResources.so` trong APK Liên Quân.

## Cấu trúc

- **Source/**: project đầy đủ để build EXE, mở `Source\Il2CppDumper.sln` trong Visual Studio.
- **Il2CppDumper_GUI/**: GUI chạy sẵn, config và các script import đi kèm.
- **build.cmd**: build source bằng .NET 8 SDK, xuất vào `Il2CppDumper_GUI`.
- **Dump_Lib_And_Metadata.bat**: chế độ dự phòng, lấy dữ liệu đã giải mã từ LDPlayer.
- **Dump_GameGuardian.sh**: script lấy dữ liệu trên Android/GameGuardian.
- **Source\Il2CppDumper\tools**: `7zip\7z.exe`, `7zip\7z.dll`, `unoodle.exe` và giấy phép đi kèm.

## Cách 1 — Dump APK / XAPK / APKS trực tiếp (khuyến nghị)

Không cần root, ADB hay LDPlayer.

1. Mở GUI.
2. Ở dòng **Binary / APK**, chọn file `.apk`, `.xapk`, `.apks` hoặc `.apkm`. Nếu muốn, kéo thả trực tiếp file vào nút **Bắt đầu Dump**.
3. Chọn **Android arch** (`Tất cả ABI` để quét mọi ABI; Liên Quân 1.65.1.1 dùng `arm64-v8a`).
4. Chọn thư mục đầu ra, bấm **Bắt đầu Dump**.

Khi đã chọn APK/XAPK, ô `global-metadata.dat` và mục CodeRegistration tự ẩn vì metadata được bóc từ trong gói. Ô metadata chỉ hiện ra khi bạn chọn `libil2cpp.so` để dump thủ công.

Tool tự động:

- Quét APK thường, hoặc mở từng split APK bên trong XAPK/APKS và tìm `libil2cpp.so` + `global-metadata.dat`.
- Với Liên Quân ACE: nhận diện `libResources.so` là container 7z dùng codec Oodle (method `0x22`), đọc bảng file bằng 7-Zip, giải nén các frame bằng `unoodle`, kiểm tra CRC32 rồi cắt ra `libil2cpp.so` và `global-metadata.dat`.
- Giải mã header metadata `0xEAB11BAF`: hỗ trợ cả layout cũ và layout đổi trường của bản 1.65+.
- Phục hồi tên codegen module bị mã hoá trong `.rodata` bằng đối chiếu số method với metadata.
- Xuất `dump.cs`, `DummyDll/`, `il2cpp.h`, `script.json`, `stringliteral.json`.

Kết quả khi kéo thả nằm tại `<thư mục file>\<tên gói>_dumped\<abi>\`. Khi chọn file rồi bấm **Bắt đầu Dump**, kết quả nằm trong thư mục đầu ra đã chọn, dưới thư mục `<abi>\`. File `global-metadata.dat` được copy thêm ra thư mục đầu ra nếu bật tuỳ chọn **Sao chép global-metadata.dat**; `libil2cpp.so` được copy nếu bật **Sao chép libil2cpp.so**.

> **Lưu ý với libil2cpp.so của Liên Quân:** một phần `.rodata` được ACE bảo vệ khi game chạy. Chế độ APK trực tiếp bỏ qua an toàn các bảng RGCTX không đọc được và ghi cảnh báo trong log; `dump.cs`, `DummyDll`, `il2cpp.h` và `script.json` vẫn được tạo. Một số địa chỉ method/generic context có thể thiếu nếu cần độ chính xác tuyệt đối 100%, hãy dùng chế độ LDPlayer bên dưới.

## Cách 2 — Dump qua LDPlayer (dự phòng)

1. Mở game (từ màn hình đăng nhập trở đi để loader đã giải mã thư viện), chạy `Dump_Lib_And_Metadata.bat`.
2. Mở GUI, chọn `libil2cpp.so`, `global-metadata.dat` và thư mục đầu ra.
3. Bấm **Bắt đầu Dump** để xuất DummyDll và các file dump.

Script LDPlayer giữ nguyên metadata gốc; GUI tự giải mã header trong bộ nhớ. Các default value chưa giải được giữ bằng `MetadataOffset` và được báo trong log.

Script tự chọn gói đang chạy trong LDPlayer (`com.garena.game.kgid` hoặc `com.garena.game.kgvn`), sau đó chép `.rodata` và `.text` đã được game giải mã trong RAM vào `libil2cpp.so`. Cách này đọc được các bảng RGCTX bị ACE che trong file APK tĩnh; log của bản dump đầy đủ sẽ không còn cảnh báo bỏ qua RGCTX.

DLL là stub để xem cấu trúc/địa chỉ. Repo không chứa dữ liệu game hoặc kết quả dump.

Bản quyền phần tùy biến: BaoNguyen. Credits và giấy phép nguồn mở nằm trong GUI/Source; giấy phép 7-Zip và oozextract/unoodle nằm trong `Source\Il2CppDumper\tools`.
