-- Dump_GameGuardian.sh
-- GameGuardian Lua script: dump libil2cpp.so da giai ma + global-metadata.dat
-- cho AOV 64-bit (kgid / kgvn, hoac bat ky package IL2CPP cung layout neu
-- co file tinh dung phien ban).
--
-- Cach dung nhanh:
--   1. Mo game trong LDPlayer / thiet bi root, vao it nhat man hinh dang nhap.
--   2. Chay Prepare_GameGuardian.bat tren PC de chep san 2 file tinh len
--      /sdcard/Download (libil2cpp_static.so + global-metadata_static.dat)
--      va push chinh script nay len /sdcard/Download/Dump_GameGuardian.sh.
--   3. Trong GameGuardian: chon process game -> chon script -> thuc thi.
--
-- Ket qua:
--   /sdcard/Download/libil2cpp.so
--   /sdcard/Download/global-metadata.dat
--
-- Luu y:
--   - Script khong hardcode kgid; no lay package dang duoc GameGuardian gan vao.
--   - Script chi doc RAM, khong ghi vao bo nho game va khong kill process.
--   - Header global-metadata.dat giu nguyen; Il2CppDumper GUI se tu giai ma
--     header (ca layout cu 0xEAB11BAF va layout AOV 1.65+).
--   - Can co libil2cpp_static.so dung phien ban. Script doc ELF cua file nay de
--     tinh base/offset, sau do ghep .rodata + .text da giai ma tu RAM.

local OUT_DIR = "/sdcard/Download"
local STATIC_LIB_CANDIDATES = {
    "/sdcard/Download/libil2cpp_static.so",
    "/sdcard/Download/AOV_GG/libil2cpp_static.so"
}
local STATIC_META_CANDIDATES = {
    "/sdcard/Download/global-metadata_static.dat",
    "/sdcard/Download/AOV_GG/global-metadata_static.dat"
}

local function read_u16_le(str, pos)
    local b1, b2 = string.byte(str, pos, pos + 1)
    if not b1 or not b2 then return nil end
    return b1 + b2 * 256
end

local function read_u32_le(str, pos)
    local b1, b2, b3, b4 = string.byte(str, pos, pos + 3)
    if not b1 or not b4 then return nil end
    return b1 + b2 * 256 + b3 * 65536 + b4 * 16777216
end

local function read_u64_le(str, pos)
    local lo = read_u32_le(str, pos)
    local hi = read_u32_le(str, pos + 4)
    if not lo or not hi then return nil end
    return lo + hi * 4294967296
end

local function open_first(paths)
    for _, path in ipairs(paths) do
        local f = io.open(path, "rb")
        if f then return f, path end
    end
    return nil, nil
end

local function copy_stream(src_f, dst_f, size)
    local CHUNK = 1024 * 1024
    local remaining = size
    while remaining > 0 do
        local to_read = remaining > CHUNK and CHUNK or remaining
        local buf = src_f:read(to_read)
        if not buf or #buf == 0 then break end
        dst_f:write(buf)
        remaining = remaining - #buf
    end
    return remaining
end

local function copy_file(src_path, dst_path)
    local src = io.open(src_path, "rb")
    if not src then return false, "Khong mo duoc nguon: " .. src_path end
    local dst = io.open(dst_path, "wb")
    if not dst then
        src:close()
        return false, "Khong tao duoc file: " .. dst_path
    end
    while true do
        local buf = src:read(1024 * 1024)
        if not buf or #buf == 0 then break end
        dst:write(buf)
    end
    src:close()
    dst:close()
    return true
end

local function wait_dump_file(path, min_size)
    for _ = 1, 240 do
        local f = io.open(path, "rb")
        if f then
            local sz = f:seek("end")
            if sz and sz >= min_size then
                f:seek("set", 0)
                return f
            end
            f:close()
        end
        gg.sleep(250)
    end
    return io.open(path, "rb")
end

local function dump_range(pkg, start_addr, end_addr)
    local ret = gg.dumpMemory(start_addr, end_addr - 1, OUT_DIR)
    if type(ret) == "string" then
        return nil, ret
    end
    local path = string.format("%s/%s-%x-%x.bin", OUT_DIR, pkg, start_addr, end_addr)
    local f = wait_dump_file(path, end_addr - start_addr)
    if not f then
        return nil, "Khong mo duoc file dump: " .. path
    end
    return f, path
end

local function find_base_address(lib_ranges, ph_ro)
    local expected_ro_bytes = math.floor((ph_ro.filesz + 4095) / 4096) * 4096
    for _, r in ipairs(lib_ranges) do
        if r["end"] - r.start == expected_ro_bytes then
            return r.start
        end
    end
    for _, r in ipairs(lib_ranges) do
        local sz = r["end"] - r.start
        if sz >= ph_ro.filesz and sz < ph_ro.filesz + 0x200000 then
            return r.start
        end
    end
    return nil
end

local function main()
    gg.toast("Dang tim libil2cpp.so trong RAM...")
    local pkg = gg.getTargetPackage()
    if not pkg or pkg == "" then
        gg.alert("Khong xac dinh duoc package dang chay.\nHay chon dung process game trong GameGuardian.")
        return
    end

    local lib_ranges = gg.getRangesList("libil2cpp.so")
    if not lib_ranges or #lib_ranges == 0 then
        gg.alert("Khong tim thay libil2cpp.so trong RAM!\nHay mo game den it nhat man hinh dang nhap roi chay lai.")
        return
    end

    local f_static, static_path = open_first(STATIC_LIB_CANDIDATES)
    if not f_static then
        gg.alert(
            "Thieu libil2cpp_static.so!\n\n" ..
            "Chay Prepare_GameGuardian.bat tren PC de push file nay len /sdcard/Download, " ..
            "hoac chep thu cong libil2cpp.so tinh tu APK/du lieu game vao:\n" ..
            "/sdcard/Download/libil2cpp_static.so"
        )
        return
    end

    local ehdr = f_static:read(64)
    if not ehdr or #ehdr < 64 or string.byte(ehdr, 1) ~= 0x7F or string.sub(ehdr, 2, 4) ~= "ELF" then
        f_static:close()
        gg.alert("libil2cpp_static.so khong phai file ELF hop le:\n" .. static_path)
        return
    end

    local e_phoff = read_u64_le(ehdr, 33)
    local e_phnum = read_u16_le(ehdr, 57)
    if not e_phoff or not e_phnum or e_phnum <= 0 or e_phnum > 64 then
        f_static:close()
        gg.alert("ELF khong co program header hop le.")
        return
    end

    f_static:seek("set", e_phoff)
    local ph_raw = f_static:read(e_phnum * 56)
    if not ph_raw or #ph_raw < e_phnum * 56 then
        f_static:close()
        gg.alert("Khong doc duoc program header cua libil2cpp_static.so.")
        return
    end

    local load_phdrs = {}
    for i = 0, e_phnum - 1 do
        local base = i * 56 + 1
        local p_type = read_u32_le(ph_raw, base)
        local p_flags = read_u32_le(ph_raw, base + 4)
        local p_offset = read_u64_le(ph_raw, base + 8)
        local p_vaddr = read_u64_le(ph_raw, base + 16)
        local p_filesz = read_u64_le(ph_raw, base + 32)
        if p_type == 1 and p_filesz and p_filesz > 0 then
            table.insert(load_phdrs, {
                flags = p_flags,
                offset = p_offset,
                vaddr = p_vaddr,
                filesz = p_filesz
            })
        end
    end

    local ph_ro = load_phdrs[1]
    local ph_tx = load_phdrs[2]
    if not ph_ro or not ph_tx then
        f_static:close()
        gg.alert("Khong tim thay hai LOAD segment cua libil2cpp.so.")
        return
    end

    local static_size = f_static:seek("end")
    local after_tx = ph_tx.offset + ph_tx.filesz
    if static_size < after_tx then
        f_static:close()
        gg.alert("libil2cpp_static.so bi thieu du lieu (file tinh khong day du).")
        return
    end

    local base_addr = find_base_address(lib_ranges, ph_ro)
    if not base_addr then
        f_static:close()
        gg.alert("Khong tim thay base address cua libil2cpp.so trong RAM.\nHay mo game lai roi thu lai.")
        return
    end

    local ro_patch_start = 0x1600000
    if ph_ro.filesz <= ro_patch_start then
        f_static:close()
        gg.alert("Layout libil2cpp.so khong duoc ho tro (ph_ro.filesz qua nho).")
        return
    end

    local ro_page_bytes = math.floor((ph_ro.filesz + 4095) / 4096) * 4096
    local ro_mem_start = base_addr
    local ro_mem_end = base_addr + ro_page_bytes
    local tx_page_vaddr = math.floor(ph_tx.vaddr / 4096) * 4096
    local tx_pad = ph_tx.vaddr - tx_page_vaddr
    local tx_mem_start = base_addr + tx_page_vaddr
    local tx_mem_end = base_addr + math.floor((ph_tx.vaddr + ph_tx.filesz + 4095) / 4096) * 4096

    gg.toast("Buoc 1/3: Dump vung ELF da giai ma tu RAM...")
    local f_ro, ro_path_or_err = dump_range(pkg, ro_mem_start, ro_mem_end)
    if not f_ro then
        f_static:close()
        gg.alert("Khong dump duoc vung ELF goc:\n" .. tostring(ro_path_or_err))
        return
    end

    local f_tx, tx_path_or_err = dump_range(pkg, tx_mem_start, tx_mem_end)
    if not f_tx then
        f_ro:close()
        f_static:close()
        gg.alert("Khong dump duoc vung .text:\n" .. tostring(tx_path_or_err))
        return
    end

    local ro_path = ro_path_or_err
    local tx_path = tx_path_or_err
    local ro_patch_len = ph_ro.filesz - ro_patch_start

    gg.toast("Buoc 2/3: Ghep libil2cpp.so...")
    local out_lib_path = OUT_DIR .. "/libil2cpp.so"
    os.remove(out_lib_path)
    local f_out = io.open(out_lib_path, "wb")
    if not f_out then
        f_ro:close(); f_tx:close(); f_static:close()
        os.remove(ro_path); os.remove(tx_path)
        gg.alert("Khong tao duoc file:\n" .. out_lib_path)
        return
    end

    f_static:seek("set", 0)
    copy_stream(f_static, f_out, ro_patch_start)

    f_ro:seek("set", ro_patch_start)
    copy_stream(f_ro, f_out, ro_patch_len)

    if ph_tx.offset > ph_ro.filesz then
        f_static:seek("set", ph_ro.filesz)
        copy_stream(f_static, f_out, ph_tx.offset - ph_ro.filesz)
    end

    f_tx:seek("set", tx_pad)
    copy_stream(f_tx, f_out, ph_tx.filesz)

    if static_size > after_tx then
        f_static:seek("set", after_tx)
        copy_stream(f_static, f_out, static_size - after_tx)
    end

    local out_lib_size = f_out:seek("end")
    f_out:close()
    f_ro:close()
    f_tx:close()
    f_static:close()
    os.remove(ro_path)
    os.remove(tx_path)

    gg.toast("Buoc 3/3: Copy global-metadata.dat...")
    local meta_candidates = {}
    table.insert(meta_candidates, "/sdcard/Android/data/" .. pkg .. "/files/il2cpp/Metadata/global-metadata.dat")
    for _, p in ipairs(STATIC_META_CANDIDATES) do table.insert(meta_candidates, p) end
    local out_meta_path = OUT_DIR .. "/global-metadata.dat"
    table.insert(meta_candidates, out_meta_path)

    local meta_src = nil
    for _, p in ipairs(meta_candidates) do
        local f = io.open(p, "rb")
        if f then
            f:close()
            meta_src = p
            break
        end
    end

    local meta_status
    if not meta_src then
        meta_status = "KHONG TIM THAY metadata"
    elseif meta_src == out_meta_path then
        meta_status = "Dang dung file metadata hien co"
    else
        local ok, err = copy_file(meta_src, out_meta_path)
        if ok then
            meta_status = "Da copy"
        else
            meta_status = "Loi: " .. tostring(err)
        end
    end

    gg.alert(
        "DUMP HOAN TAT!\n\n" ..
        "Package: " .. pkg .. "\n" ..
        "Base: 0x" .. string.format("%x", base_addr) .. "\n" ..
        "libil2cpp.so: " .. tostring(out_lib_size) .. " bytes\n" ..
        "global-metadata.dat: " .. meta_status .. "\n\n" ..
        "Luu tai: " .. OUT_DIR .. "\n" ..
        "Header metadata giu nguyen; Il2CppDumper GUI se tu giai ma.\n" ..
        "Chep libil2cpp.so + global-metadata.dat ve PC roi dump bang GUI."
    )
end

local ok, err = pcall(main)
if not ok then
    gg.alert("Loi script GameGuardian:\n" .. tostring(err))
end
