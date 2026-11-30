# DANNY ver5.7.122026 — TAB "CÀI MÁY IN 1 CHẠM"

> Tài liệu hướng dẫn sử dụng và vận hành tính năng mới.
> Bổ sung vào bản `v5.7.0` — **không sửa, không xóa bất kỳ chức năng cũ nào**.

---

## 1. TỔNG QUAN

Tab mới nằm ở vị trí cuối cùng: **`CÀI MÁY IN 1 CHẠM`**

Mục tiêu: giúp người vận hành (đơn vị không rành IT) cài driver máy in và
sửa lỗi chia sẻ máy in LAN trong **1 chạm**, hoạt động **100% offline**
(máy quân sự cách ly hoàn toàn khỏi Internet).

### Bốn module trong tab

| # | Module | Chức năng | Cần Internet? |
|---|--------|-----------|----------------|
| 1 | **Auto-Detection** | Nhận diện máy in USB (WMI) và máy in LAN (TCP 9100 + SNMP v2c) | Không |
| 2 | **Silent Installation** | Kiểm tra SHA-256 → `pnputil` → đăng ký Spooler → tạo cổng/máy in | Không |
| 3 | **LAN Auto-Fixer** | Sửa lỗi `0x0000011b` / `0x00000709` / `0x00000040` + Rollback Registry | Không |
| 4 | **Repository Updater** | Tải driver mới từ Microsoft Update Catalog, kiểm duyệt, đóng gói delta | **Có** (chạy trên máy kỹ thuật) |

---

## 2. CẤU TRÚC KHO DRIVER OFFLINE

```text
<Thư mục chạy phần mềm>/
├── manifest.json                 ← Bảng ánh xạ HardwareID / SNMP → Driver + SHA-256
├── watchlist.json                ← Danh sách theo dõi cập nhật driver
├── Drivers/                      ← Lõi driver gốc (.inf/.cat/.dll/.sys) — giữ chữ ký WHQL
│   ├── Canon_LBP2900_x64/
│   ├── Ricoh_MP5055_Universal/
│   └── HP_Universal_PCL6_x64/
├── Archive/                      ← Bản driver cũ (dự phòng Rollback)
├── Staging/                      ← Thư mục tạm khi tải & kiểm duyệt driver mới
└── Logs/                         ← Nhật ký cài đặt + file backup Registry (.reg)
```

> ⚠️ **KHÔNG lưu file cài đặt `.exe`.** Chỉ lưu lõi driver gốc để giữ nguyên
> chữ ký số WHQL — Windows mới tin cậy driver đó.

### 2.1. Cấu trúc `manifest.json`

```json
[
  {
    "id": "canon_lbp2900_x64",
    "name": "Canon LBP2900",
    "group": "USB_Dedicated",
    "arch": "x64",
    "connection": "USB",
    "driver_ver": "01/01/2015,1.0.0.0",
    "hardware_ids": [
      "USBPRINT\\CANONLBP2900",
      "USB\\VID_04A9&PID_2676"
    ],
    "inf_path": "Drivers\\Canon_LBP2900_x64\\CNAB4STK.INF",
    "driver_model_name": "Canon LBP2900",
    "printer_name": "Canon LBP2900",
    "sha256": "",
    "note": "Ghi chu cho người vận hành"
  },
  {
    "id": "ricoh_pcl6_uni_x64",
    "name": "Ricoh PCL6 Universal Driver",
    "group": "LAN_Universal",
    "arch": "x64",
    "connection": "LAN",
    "driver_ver": "05/10/2025,4.36.0.0",
    "snmp_keywords": ["RICOH", "Aficio", "MP 5055", "IM 4000"],
    "inf_path": "Drivers\\Ricoh_MP5055_Universal\\oemsetup.inf",
    "driver_model_name": "RICOH PCL6 UniversalDriver V4.36",
    "sha256": ""
  }
]
```

| Trường | Ý nghĩa |
|--------|---------|
| `id` | Khóa duy nhất, dùng tham chiếu trong CLI (`--driver <id>`) |
| `group` | `USB_Dedicated` (driver riêng USB) hoặc `LAN_Universal` (PCL6 Universal) |
| `arch` | `x64` / `x86` / `x64_arm64` |
| `connection` | `USB` hoặc `LAN` |
| `driver_ver` | Định dạng `MM/dd/yyyy,1.0.0.0` (khớp trường `DriverVer` trong `.inf`) |
| `hardware_ids` | Danh sách Hardware ID để nhận diện máy in USB |
| `snmp_keywords` | Từ khóa trong tên model để nhận diện máy in LAN qua SNMP |
| `inf_path` | Đường dẫn tương đối tới file `.inf` (so với thư mục phần mềm) |
| `driver_model_name` | Tên driver đăng ký trong Print Spooler (`Add-PrinterDriver -Name`) |
| `sha256` | SHA-256 của file `.inf`. **Để trống = bỏ qua kiểm tra** (có cảnh báo) |

### 2.2. Cấu trúc `watchlist.json`

```json
[
  {
    "id": "canon_lbp2900_x64",
    "name": "Canon LBP2900",
    "group": "USB_Dedicated",
    "arch": "x64",
    "search_keyword": "Canon LBP2900",
    "hardware_ids": ["USBPRINT\\CANONLBP2900"],
    "direct_url": "",
    "auto_update": false,
    "pin_version": "01/01/2015,1.0.0.0",
    "note": "KHÔNG cập nhật tự động — dòng máy phổ biến, driver hiện tại chạy ổn định"
  },
  {
    "id": "ricoh_pcl6_uni_x64",
    "name": "Ricoh PCL6 Universal Driver",
    "group": "LAN_Universal",
    "arch": "x64",
    "search_keyword": "Ricoh PCL6 Universal Driver",
    "hardware_ids": [],
    "direct_url": "",
    "auto_update": true,
    "pin_version": "",
    "note": ""
  }
]
```

| Trường | Ý nghĩa |
|--------|---------|
| `search_keyword` | Từ khóa tìm trên Microsoft Update Catalog (nhóm LAN) hoặc Hardware ID (nhóm USB) |
| `direct_url` | Link tải trực tiếp — ưu tiên hơn `search_keyword` |
| `auto_update` | `false` = **bỏ qua** khi cập nhật tự động (dòng máy cũ ổn định) |
| `pin_version` | Ghim phiên bản — có giá trị thì bỏ qua mọi bản mới hơn |

---

## 3. HƯỚNG DẪN SỬ DỤNG TỪNG BƯỚC

### Bước 1 — Nhận diện thiết bị

```
┌─ Panel điều khiển ──────────────────────────────────────────────┐
│ [NHẬN DIỆN MÁY IN USB]              [QUÉT MẠNG LAN]            │
│ Dài IP LAN: [____]  Đến: [____]  Cổng RAW: [9100]             │
│ IP máy chủ: [____]  Tài khoản: [____]  Mật khẩu: [____]        │
│ ☐ AllowInsecureGuestAuth (cảnh báo bảo mật)  ☐ Quét cả /16      │
└─────────────────────────────────────────────────────────────────┘
```

**Nhận diện USB** — truy vấn WMI `Win32_PnPEntity`, lọc `PNPClass='Printer'`
hoặc `ConfigManagerErrorCode=28` (chưa có driver), trích `HardwareID`, đối chiếu
`hardware_ids` trong manifest.

**Quét mạng LAN** — quét đa luồng dải IP qua **TCP 9100** (RAW printing),
rồi gửi **SNMP v1/v2c** (UDP 161, community `public`) truy vấn 2 OID:

| OID | Ý nghĩa |
|-----|---------|
| `1.3.6.1.2.1.25.3.2.1.3.1` | `hrDeviceDescr` — tên model chính xác |
| `1.3.6.1.2.1.1.1.0` | `sysDescr` — thông tin dự phòng |

> Dải IP mặc định được **tự động điền** theo subnet hiện tại.
> Bỏ chọn "Quét cả /16" nếu chỉ muốn quét nhanh 1 dải /24.

### Bước 2 — Cài driver (1 chạm)

1. Chọn dòng máy in ở bảng **THIẾT BỊ IN ĐÃ NHẬN DIỆN** (driver phù hợp được
   tự động chọn ở bảng bên phải).
2. Nhấn **`CÀI DRIVER (1 CHẠM)`**.

Quy trình tự động gồm 4 bước:

```
[0/3] Kiểm tra toàn vẹn (SHA-256)
      └─ SAI LỆCH → DỪNG, không cài, ghi cảnh báo
[1/3] pnputil.exe /add-driver "<inf>" /install        → Driver Store
[2/3] Add-PrinterDriver -Name "<driver_model_name>"   → Print Spooler
      └─ fallback cho Win 7: rundll32 printui.dll,PrintUIEntry /ia /m /f
[3/3] Add-PrinterPort -Name "IP_<IP>" + Add-Printer   → máy in LAN
```

### Bước 3 — Sửa lỗi chia sẻ LAN

Nhấn **`SỬA LỖI CHIA SẺ LAN`**:

| Bước | Nội dung |
|------|----------|
| 0 (bắt buộc) | `reg export` sao lưu các nhánh Registry chuẩn bị can thiệp → `Logs\Backup_Registry_<timestamp>.reg` |
| 1 | Sửa lỗi `0x0000011b` (máy chủ chia sẻ): `HKLM\SYSTEM\CurrentControlSet\Control\Print` → DWORD `RpcAuthnLevelPrivacyEnabled = 0` |
| 2 | Sửa lỗi `0x00000709` / `0x00000040` (máy khách): `HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC` → DWORD `RpcUseNamedPipeProtocol = 1`, `RpcProtocols = 7` |
| 3 | Dịch vụ `Spooler` + `FDResPub` (Automatic); mở Firewall nhóm *File and Printer Sharing* (Private + Domain); tuỳ chọn `cmdkey /add:<IP> /user /pass`; tuỳ chọn nâng cao `AllowInsecureGuestAuth = 1` |
| 4 | `net stop spooler && net start spooler` |

### Bước 4 — Rollback (khôi phục cài đặt gốc)

Nhấn **`KHÔI PHỤC (ROLLBACK)`** → chọn file `.reg` trong danh sách
(mới nhất ở trên) → xác nhận → `reg import` + khởi động lại Spooler.

### Bước 5 — Kiểm tra toàn vẹn

Nhấn **`KIỂM TRA TOÀN VẸN`** → tính SHA-256 từng file `.inf` và đối chiếu manifest.

Kết quả gồm 4 trạng thái:

| Trạng thái | Ý nghĩa |
|-----------|---------|
| `OK` | Hash khớp — sẵn sàng cài |
| `BO QUA` | Manifest chưa khai báo `sha256` (cảnh báo nhẹ) |
| `THIẾU FILE` | Chưa bổ sung file driver vào `Drivers\<id>\` |
| `LỖI` | **Hash sai — driver bị sửa đổi, KHÔNG được cài** |

### Bước 6 — Cập nhật kho driver (máy kỹ thuật có Internet)

Nhấn **`CẬP NHẬT KHO DRIVER`**. Quy trình 5 bước:

```
1. Fetch   — truy vấn Microsoft Update Catalog, lọc theo kiến trúc + ngày
              phát hành mới nhất, tải file .cab vào Staging/
2. Extract — expand.exe -F:* <file.cab> <Staging_Temp>   (7z.exe nếu là .exe)
3. Version Diff — đọc trường DriverVer trong .inf, so sánh manifest.json.
              CHỈ tiếp tục nếu phiên bản MỚI HƠN.
4. Security Gate — Get-AuthenticodeSignature trên .cat (chỉ nhận "Valid")
              + MpCmdRun.exe -Scan -ScanType 3 -File "<Staging_Temp>"
5. Index & Pack — bản cũ → Archive/, bản mới → Drivers/, tính lại SHA-256,
              cập nhật manifest.json, xuất gói Update_YYYY_MM_DD.zip
```

> ⚠️ **Trên máy air-gapped:** chức năng này sẽ báo *"Máy không có Internet"*
> và dừng an toàn — không có tác động gì lên hệ thống.
>
> Gói delta (`Update_YYYY_MM_DD.zip`) chỉ gồm driver mới + `manifest.json` —
> mang sang máy cách ly rồi giải nén đè vào thư mục phần mềm.

---

## 4. CÁCH THÊM DRIVER MỚI VÀO KHO (KHÔNG CẦN BUILD LẠI)

1. Tạo thư mục `Drivers\<id_moi>\` cạnh phần mềm.
2. Copy lõi driver gốc (`.inf`, `.cat`, `.dll`, `.sys`) vào đó.
3. Thêm một mục vào `manifest.json`:

```json
{
  "id": "ten_moi",
  "name": "Tên hiển thị",
  "group": "LAN_Universal",
  "arch": "x64",
  "connection": "LAN",
  "driver_ver": "01/01/2026,1.0.0.0",
  "snmp_keywords": ["TỪ KHÓA MODEL"],
  "inf_path": "Drivers\\ten_moi\\driver.inf",
  "driver_model_name": "Tên driver trong Spooler",
  "sha256": "<SHA-256 của file .inf>"
}
```

4. Tính SHA-256:

```powershell
Get-FileHash ".\Drivers\ten_moi\driver.inf" -Algorithm SHA256
```

5. (Tuỳ chọn) Thêm dòng tương ứng vào `watchlist.json` để theo dõi cập nhật.

> **Lưu ý:** `driver_model_name` phải **khớp chính xác** tên driver mà
> file `.inf` khai báo (thường nằm trong `[Manufacturer]` hoặc
> `PrintUI` → `Models`). Sai tên này `Add-PrinterDriver` sẽ thất bại.

---

## 5. CLI (HEADLESS) — CHẠY TỰ ĐỘNG KHÔNG CẦN GIAO DIỆN

```bash
# Nhận diện máy in USB + quét LAN
Danny.exe --print-detect --ip-start 192.168.1.1 --ip-end 192.168.1.254

# Cài driver theo id trong manifest
Danny.exe --print-install --driver ricoh_pcl6_uni_x64 --ip 192.168.1.50

# Kiểm tra toàn vẹn kho driver
Danny.exe --print-verify

# Sửa lỗi chia sẻ máy in LAN
Danny.exe --print-fix-lan --server-ip 192.168.1.50 --user admin --pass "***"

# Khôi phục cài đặt gốc (mặc định dùng backup mới nhất)
Danny.exe --print-rollback
Danny.exe --print-rollback Backup_Registry_20261130_101500.reg

# Cập nhật kho driver (CHỈ trên máy có Internet)
Danny.exe --print-update-repo
```

| Tham số | Ý nghĩa |
|---------|---------|
| `--driver <id>` | Id driver trong `manifest.json` |
| `--ip-start` / `--ip-end` | Đầu / cuối dải IP cần quét |
| `--server-ip` | IP máy chủ chia sẻ máy in (cho `cmdkey`) |
| `--user` / `--pass` | Tài khoản lưu vào Credential Manager |
| `--backup <file.reg>` | File backup cụ thể (mặc định: mới nhất) |
| `--insecure-guest` | Bật `AllowInsecureGuestAuth` (⚠️ chỉ trên mạng tin cậy) |

---

## 6. YÊU CẦU KỸ THUẬT

| Hạng mục | Yêu cầu |
|----------|----------|
| Hệ điều hành | Windows 7 / 10 / 11 (32-bit & 64-bit) |
| .NET | .NET 8 Desktop Runtime (bản phân phối đã kèm sẵn) |
| Quyền | **Administrator** — `app.manifest` khai báo `requireAdministrator` |
| Mạng | Air-gapped OK (trừ module 4 cần Internet) |
| Dependency | `System.Management` (đã có sẵn trong .NET 8) |
| Công cụ ngoài | `pnputil.exe`, `expand.exe`, `printui.dll`, `powershell.exe` (đều có sẵn trong Windows) |

---

## 7. BẢO MẬT

| Cơ chế | Chi tiết |
|---------|----------|
| **Kiểm tra toàn vẹn** | SHA-256 bắt buộc trước mỗi lần cài — lệch hash = dừng ngay |
| **Chữ ký số** | Module 4 chỉ chấp nhận `.cat` có trạng thái `Valid` |
| **Quét virus** | Module 4 quét thư mục staging bằng Windows Defender trước khi đưa vào kho |
| **Backup Registry** | Bắt buộc trước mọi thay đổi Registry — có nút Rollback |
| **Cảnh báo guest** | `AllowInsecureGuestAuth = 1` chỉ bật trên mạng nội bộ tin cậy, có cảnh báo đỏ trong log |
| **Tài khoản** | `cmdkey` lưu mật khẩu trong Credential Manager của Windows (mã hoá) |

---

## 8. XỬ LÝ SỰ CỐ

| Hiện tượng | Nguyên nhân | Khắc phục |
|------------|-------------|-----------|
| `THIẾU FILE DRIVER` | Chưa copy lõi driver vào `Drivers\<id>\` | Bổ sung file `.inf`/`.cat`/`.dll`/`.sys` |
| `LỖI — SHA-256 KHÔNG KHỚP` | File driver bị sửa đổi hoặc sai phiên bản | Copy lại từ nguồn gốc; cập nhật `sha256` trong manifest nếu đây là bản mới |
| `pnputil` báo lỗi | Driver không tương thích kiến trúc | Kiểm tra `arch` trong manifest đúng với driver (x64/x86) |
| `Add-PrinterDriver` thất bại | Sai `driver_model_name` | Mở `.inf`, tìm đúng tên driver trong `[Manufacturer]` |
| Không tìm thấy máy in LAN | Máy in không mở cổng 9100, hoặc sai dải IP | Kiểm tra bằng `Test-NetConnection <IP> -Port 9100`; bật "Quét cả /16" |
| Tên model rỗng khi quét LAN | Thiết bị không bật SNMP | Dùng tên do người dùng nhập tay; nhiều máy in Ricoh/HP mặc định đã bật SNMP v2c |
| Vẫn lỗi `0x00000709` sau khi sửa | Chưa khởi động lại máy | Khởi động lại máy sau khi chạy xong Module 3 |
| Máy khách không in được | Thiếu thông tin đăng nhập máy chủ | Nhập IP máy chủ + tài khoản ở panel điều khiển rồi chạy lại Module 3 |

---

## 9. KIỂM THỬ

| Hạng mục | Trạng thái |
|----------|-----------|
| Build Release (`.NET 8`, framework-dependent) | ✅ 0 error |
| `app.manifest` giữ `requireAdministrator` | ✅ không thay đổi |
| Các chức năng cũ (9 tab) | ✅ không sửa, không xóa |
| Nhận diện USB (WMI) | ✅ phát hiện `FX DocuPrint M375 z` trên máy thật |
| Quét LAN (TCP 9100) | ✅ 30 host / 0.3 s |
| SHA-256 khớp → cho phép cài | ✅ `[ OK ] SHA-256 khop` |
| SHA-256 lệch → chặn cài | ✅ `[LOI] DUNG - sai lech hash` |
| Đọc/ghi `manifest.json` (snake_case) | ✅ |
| Kiểm tra overlap layout | ✅ không có control bị chồng lấn |

---

**Phần mềm:** Danny ver5.7.122026 — Trợ lý Công nghệ Thông tin
**Tác giả:** Trung tá Đoàn Danh Quyết — Cellphone: 0366.714.139
