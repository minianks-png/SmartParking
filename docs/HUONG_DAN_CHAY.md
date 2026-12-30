# Hướng dẫn chạy

## Chuẩn bị

1. Cài .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
2. Giải nén dự án vào thư mục cố định, ví dụ `D:\SmartParking`.
3. Đóng server bản cũ nếu đang mở. Lần chạy đầu cần Internet để tải gói NuGet.

## Cách 1: tất cả trên một máy

1. Mở `1_CHAY_TREN_MAY_NAY.bat`.
2. Đợi build xong. Cửa sổ **SmartParking Server**, DesktopApp, IoT Simulator và trang web lần lượt mở.
3. Đăng nhập DesktopApp bằng `admin` / `123456`.
4. Trên IoT Simulator nhập biển số, chọn loại xe, bấm **Gửi xe vào**. Sơ đồ trên DesktopApp và web cập nhật theo.

Đóng cửa sổ SmartParking Server là dừng hệ thống.

## Cách 2: nhiều máy trong cùng mạng

**Trên máy chủ**

1. Mở `2_MAY_CHU_LAN.bat`. Lần đầu Windows hỏi quyền mở tường lửa, bấm **Yes**.
2. Cửa sổ SmartParking Server hiện **địa chỉ** và **mã kết nối**. Trang web, mục **Kết nối & MQTT**, cũng hiện hai thông tin này.

**Trên máy khác**

1. Chép thư mục dự án sang, cài .NET 10 SDK.
2. Mở `3_MAY_KHAC_KET_NOI.bat`, nhập địa chỉ và mã. Lần sau chỉ cần nhấn Enter.

**Trên điện thoại hoặc máy chỉ xem web**: mở `http://<địa chỉ>:8080`, nhập mã.

## Icon trên Desktop

Mở `4_TAO_ICON_DESKTOP.bat`. File này đưa shortcut của các bản cũ vào Thùng rác rồi tạo năm shortcut mới:

| Shortcut | Mở gì |
|---|---|
| SmartParking | Tất cả trên một máy, giống file `1_...` |
| SmartParking - May chu LAN | Giống file `2_...` |
| SmartParking - Ket noi may chu | Giống file `3_...` |
| SmartParking - Desktop App | Chỉ server và DesktopApp |
| SmartParking - IoT Simulator | Chỉ server và IoT Simulator |

Chuyển thư mục dự án sang chỗ khác thì chạy lại file `4_...`, vì shortcut lưu đường dẫn cũ.

## Chạy bằng Visual Studio

Mở `SmartParking.slnx`. Chạy `SmartParking.LocalServer` trước, sau đó chạy DesktopApp và IoT Simulator.
Trên máy khác hãy dùng file `3_...`, vì địa chỉ máy chủ được truyền qua biến môi trường.

## Demo trước hội đồng

1. **Kiểm thử tải > Giờ cao điểm**, kéo lên 60 yêu cầu, bấm **Chạy kiểm thử**: 60 thiết bị tranh 8 ô, không ô nào cấp trùng.
2. **Rớt mạng giữa chừng**: thiết bị gửi lại mà không sinh lượt trùng.
3. **Tổng quan > Xem lại**, chọn tốc độ 4× hoặc 10×, bấm **Phát**: cả ngày được diễn lại.
4. **Lịch sử gửi xe > Xuất Excel** để đưa file đối soát.
5. Chạy bằng `2_MAY_CHU_LAN.bat`, vào **Khách hàng > Mã QR đặt chỗ**, quét bằng điện thoại cùng Wi-Fi và giữ một ô. Đồng hồ đếm ngược hiện trên cả điện thoại lẫn sơ đồ.
6. Cho xe đó vào: xe đến đúng ô đã giữ, điện thoại chuyển thành vé. Bấm **Tôi sắp ra lấy xe** để thấy cảnh báo trên máy nhân viên.
7. Cho xe ra, thu tiền (web sẽ hỏi mở ca), rồi vào **Ca làm việc > Chốt ca** với số tiền lệch để thấy yêu cầu giải trình.

Muốn thử nhanh cảnh tự nhả chỗ, vào **Khách hàng > Quy định > Sửa** và đặt thời gian giữ là 1 phút.

Trên web, xe vào/ra khi bỏ chọn **Gửi qua MQTT**, thu tiền, đổi giá đều hỏi tài khoản DesktopApp ở lần đầu.

## Lệnh phụ trong `scripts/`

| File | Công dụng |
|---|---|
| `desktop.bat`, `iot.bat`, `web.bat` | Mở riêng từng phần, tự bật server nếu chưa có |
| `check.bat` | Kiểm tra kết nối, liệt kê thiết bị đang kết nối |
| `test.bat` | Chạy kiểm thử trên database tạm; `test.bat Money` chỉ chạy nhóm tính tiền |
| `iot-cli.bat` | IoT Simulator dạng dòng lệnh |
| `firewall.bat` | Mở cổng 8080, 1883 cho mạng LAN; thêm `remove` để đóng lại |
| `import-data.bat` | Chép database từ bản cũ |
| `publish-desktop.ps1` | Đóng gói DesktopApp cho máy chưa cài .NET |

File có dấu `_` ở đầu được các file khác gọi, không chạy trực tiếp.

## Dùng lại dữ liệu của bản cũ

Gói tải về không kèm database, nên giải nén không thể ghi đè dữ liệu đang dùng. Lần chạy đầu server tự tạo database mới.

- **Từ bản 6.0 trở lên:** đóng server, chép cả thư mục `data` của bản cũ sang bản mới trước khi chạy.
- **Từ bản cũ hơn** (file ở `SmartParking.LocalServer/data/shared.sqlite3`): đóng server, chạy `scripts/import-data.bat` rồi nhập đường dẫn thư mục bản cũ. Nếu bản mới đã chạy một lần thì đổi tên `data/shared.sqlite3` của nó trước.

## Lỗi thường gặp

| Hiện tượng | Cách xử lý |
|---|---|
| Không mở được cổng 8080 hoặc 1883 | Đóng cửa sổ server cũ rồi chạy lại |
| “Server đang chạy ở chế độ một máy” | Đóng cửa sổ SmartParking Server, mở lại file `2_...` |
| Máy khác không kết nối được | Kiểm tra hai máy cùng mạng; chạy lại `scripts/firewall.bat` bằng quyền Administrator |
| Wi-Fi trường học không kết nối được | Mạng thường chặn các máy thấy nhau, hãy phát Wi-Fi từ điện thoại |
| Màn đăng nhập báo “Mất kết nối máy chủ” | Mở lại server; dòng trạng thái tự chuyển sang màu xanh sau vài giây |
| Icon trên Desktop bị trắng | Chạy lại `4_TAO_ICON_DESKTOP.bat` |
| “Mở ca làm việc trước khi thu tiền” | Mở ca ở mục **Ca làm việc** trên DesktopApp hoặc web |
| Xe không vào được, báo còn nợ | Thu hoặc hủy hóa đơn cũ ở trang **Thanh toán** |
| Điện thoại không mở được mã QR | Chạy server bằng `2_MAY_CHU_LAN.bat`, dùng chung Wi-Fi |
| “Sai mật khẩu quá nhiều lần” | Chờ hết số phút ghi trong thông báo |
| Đổi mạng, địa chỉ thay đổi | Mở file `3_...`, gõ `M` để nhập lại |
| Muốn đổi mã kết nối | Đóng server, xóa `data/lan_access.json`, chạy lại |

Dữ liệu trong mạng LAN chưa được mã hóa. Chỉ dùng trong mạng tin cậy, không mở cổng ra Internet.
