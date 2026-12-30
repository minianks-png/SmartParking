# SmartParking – Quản lý bãi đỗ xe (C# / .NET 10)

Hệ thống ba tầng chạy trong mạng nội bộ: **Device** (cổng xe), **Server** (xử lý, lưu trữ), **App** (nhân viên sử dụng).

## Chạy nhanh

Cần có:

- Windows 10 hoặc 11 (64-bit).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Đủ để chạy mọi file `.bat`.
- Chỉ khi muốn mở và sửa mã nguồn: Visual Studio 2026 (18.0) trở lên, chọn workload **.NET desktop development**. Visual Studio 2022 không build được .NET 10.

Bấm đúp file cần dùng:

| Muốn làm gì | Mở file |
|---|---|
| Chạy tất cả trên một máy | `1_CHAY_TREN_MAY_NAY.bat` |
| Máy này làm máy chủ cho các máy khác | `2_MAY_CHU_LAN.bat` |
| Máy này kết nối vào máy chủ | `3_MAY_KHAC_KET_NOI.bat` |
| Đặt icon lên Desktop, dọn shortcut bản cũ | `4_TAO_ICON_DESKTOP.bat` |

Đăng nhập DesktopApp: `admin` / `123456` (database mới). Trang web: http://127.0.0.1:8080

Hướng dẫn từng bước và xử lý lỗi: [docs/HUONG_DAN_CHAY.md](docs/HUONG_DAN_CHAY.md). Cách hệ thống hoạt động: [docs/CACH_HOAT_DONG.md](docs/CACH_HOAT_DONG.md). Đưa dự án lên GitHub: [docs/DUA_LEN_GITHUB.md](docs/DUA_LEN_GITHUB.md).

## Cấu trúc thư mục

```
SmartParking/
├─ 1_CHAY_TREN_MAY_NAY.bat, 2_..., 3_..., 4_...   Các file để chạy
├─ SmartParking.slnx                       Mở bằng Visual Studio
├─ src/
│  ├─ Device/
│  │   ├─ SmartParking.IotSimulator        Mô phỏng thiết bị ở cổng (WPF)
│  │   └─ SmartParking.GateClient          Gửi yêu cầu, nhận kết quả qua MQTT
│  ├─ Server/SmartParking.LocalServer      Máy chủ
│  │   ├─ Mqtt/       MQTT broker và client
│  │   ├─ Linked/     Nghiệp vụ gửi xe, REST API
│  │   ├─ Core/       HTTP, SQLite, mã kết nối
│  │   ├─ Database/   SQL script
│  │   ├─ public/     Trang web (css, js, fonts)
│  │   └─ Tools/      Công cụ dòng lệnh
│  ├─ App/SmartParking.DesktopApp          Ứng dụng của nhân viên (WPF)
│  │   └─ Views/      Windows, Pages, Dialogs, Controls
│  └─ Shared/
│      ├─ SmartParking.Client              Gọi server, xử lý của từng trang (ViewModel)
│      ├─ SmartParking.Domain              Thực thể và công thức tính phí
│      ├─ SmartParking.Application         Quy tắc tài khoản
│      ├─ SmartParking.Infrastructure      EF Core, bản sao dữ liệu cho máy khác
│      └─ SmartParking.Ui                  Màu, kiểu nút, hình xe, icon dùng chung
├─ tests/                                  Kiểm thử, mỗi file một nhóm: Gate, Money, Accounts...
├─ scripts/                                Lệnh phụ, xem docs/HUONG_DAN_CHAY.md
├─ data/                                   Database, tự tạo khi chạy lần đầu (không đưa lên GitHub)
└─ docs/                                   Báo cáo, biểu đồ, ảnh giao diện, hướng dẫn
```
