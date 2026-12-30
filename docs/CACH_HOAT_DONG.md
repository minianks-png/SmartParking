# Cách hoạt động

![Tổng quan](bieu-do/H1_1_TongQuan.png)

## Ai làm việc gì

| Thành phần | Nhiệm vụ | Nói chuyện với server bằng |
|---|---|---|
| IoT Simulator | Gửi biển số khi xe đến cổng, mở barrier theo kết quả | MQTT, cổng 1883 |
| LocalServer | Kiểm tra, cấp ô, tính phí, lưu dữ liệu, báo thay đổi | – |
| DesktopApp | Nhân viên cho xe vào/ra, thu tiền, xem báo cáo, quản lý tài khoản | REST, cổng 8080; nhận thông báo qua MQTT |
| Trang web | Theo dõi bãi, cho xe vào/ra, thu tiền, xem kết nối | REST, cổng 8080 |

Chỉ server được ghi phiên gửi xe, hóa đơn và tài khoản. Nhờ vậy nhiều máy cùng thao tác mà không cấp trùng ô.

## Một xe vào bãi

1. IoT Simulator gửi `smartparking/gate/entry/request` gồm `requestId`, biển số, loại xe.
2. Server mở một giao dịch SQLite. Nếu `requestId` đã xử lý, server trả lại kết quả cũ.
3. Server kiểm tra biển số, xe chưa ở trong bãi, rồi chọn ô trống đầu tiên đúng loại: A01–A04 cho xe máy, B01–B04 cho ô tô.
4. Sau khi lưu xong, server gửi `gate/entry/result`. IoT Simulator mở barrier hoặc hiện lý do từ chối.
5. Server phát `system/data/changed`. DesktopApp trên mọi máy tải lại dữ liệu; trang web tự làm mới mỗi giây.

![Xe vào](bieu-do/H2_4_Sequence_XeVao.png)

## Một xe ra bãi

1. Server tìm phiên đang gửi, tính phí theo số đêm, đóng phiên và tạo hóa đơn **chờ thanh toán**.
2. Nhân viên thu tiền rồi xác nhận trên DesktopApp hoặc web. Lúc này doanh thu mới được cộng.

| Loại xe | Ra trong ngày | Mỗi đêm |
|---|---|---|
| Xe máy | 5.000 ₫ | 10.000 ₫ |
| Ô tô | 30.000 ₫ | 60.000 ₫ |

Gửi dưới 4 giờ thì tính giá trong ngày dù có qua 0 giờ, nên xe vào 23:55 ra 00:05 không bị tính một đêm. Quản trị viên đổi giá và mốc giờ ở trang web, mục **Thanh toán**.

## Ai được làm gì

| Đường vào | Cần gì |
|---|---|
| Thiết bị ở cổng, qua MQTT | Mã kết nối |
| Nhân viên, qua DesktopApp hoặc web: xe vào/ra, thu tiền, mở lại ô | Đăng nhập; server ghi lại tên người làm |
| Đổi bảng giá, quy định, voucher; miễn giảm, hủy hóa đơn; chặn xe; duyệt ca; quản lý tài khoản | Đăng nhập bằng tài khoản quản trị |
| Tài xế: đặt chỗ, xem vé | Không cần tài khoản, chỉ xem được đúng lượt của mình |

Khóa một tài khoản thì mọi phiên đăng nhập của tài khoản đó hết hiệu lực ngay. Sai mật khẩu 5 lần trong 5 phút thì phải chờ.

## Đặt chỗ, vé QR

1. Trang web, mục **Khách hàng > Mã QR đặt chỗ**: tài xế quét, chọn loại xe, nhập biển số.
2. Server giữ một ô 15 phút (đổi được ở **Quy định**). Tối đa một nửa số ô mỗi loại được giữ trước, mỗi điện thoại tối đa 2 chỗ.
3. Xe đúng biển số tới cổng thì vào đúng ô đã giữ. Quá giờ, tác vụ nền nhả ô; biển số đó chờ 30 phút mới tự đặt lại được.
4. Khi xe ở trong bãi, chọn ô rồi bấm **Hiện vé QR cho tài xế** (web hoặc DesktopApp). Vé có chữ ký HMAC nên không đoán được vé của xe khác.

Điện thoại chỉ mở được khi server chạy bằng `2_MAY_CHU_LAN.bat`.

## Ca làm việc và hóa đơn

- Thu tiền và bán vé tháng đều cần một ca đang mở. Tiền phải có = tiền đầu ca + hóa đơn đã thu + vé tháng đã bán.
- Chốt ca lệch tiền thì phải ghi lý do. Quản trị viên duyệt hoặc yêu cầu làm rõ; không tự duyệt ca của mình nếu bãi có quản trị viên khác.
- Nhân viên được áp voucher. Miễn giảm và hủy hóa đơn chỉ quản trị viên làm được, bắt buộc có lý do.
- Hóa đơn đã thu thì không sửa, không hủy được nữa.

## Xe nào bị từ chối ở cổng

- Biển số nằm trong danh sách chặn.
- Còn hóa đơn chưa thu ở lượt trước (tắt được ở **Quy định**).

Cả hai trường hợp đều hiện cảnh báo đỏ trên DesktopApp và web. Xe có vé tháng còn hạn được miễn phí; phần gửi ngoài hạn tính như xe thường; còn 5 ngày trở xuống thì cổng nhắc.

## Khi có sự cố

- **Cảm biến báo có vật cản rồi im lặng:** ô vẫn bị giữ. Nhân viên kiểm tra rồi bấm **Đã kiểm tra, ô đang trống** trên web.
- **Thiết bị ở cổng rớt mạng:** DesktopApp và trang web hiện cảnh báo cho tới khi thiết bị kết nối lại.
- **Database bận:** server không xác nhận bản tin MQTT mà ngắt kết nối, thiết bị gửi lại sau. `requestId` giữ cho việc gửi lại không tạo hai lượt.
- **Hỏng file dữ liệu:** `data/backups` có bản sao mỗi ngày, giữ 7 bản gần nhất. Đóng server, chép bản cần dùng đè lên `data/shared.sqlite3`.

## Xem lại và kiểm thử tải

**Tổng quan > Xem lại** dựng lại bãi xe ở bất kỳ thời điểm nào từ bảng phiên gửi và nhật ký sự kiện, chỉ đọc dữ liệu.

**Kiểm thử tải** tạo broker, bộ nghiệp vụ và database tạm riêng, cho tối đa 60 thiết bị MQTT gửi cùng lúc, rồi đếm lại trong database tạm. Code xử lý chính là code đang phục vụ bãi thật.

## DesktopApp ở máy khác

File SQLite nằm trên máy chủ nên máy khác không mở trực tiếp. DesktopApp tải dữ liệu qua `GET /api/sync` về một bản sao để hiển thị, còn mọi thao tác ghi đều gửi về server. Khi có `data/changed`, app chỉ tải phần còn có thể thay đổi (phiên đang mở, hóa đơn chưa thu, dòng mới); số dòng không khớp thì tải lại từ đầu. Mã băm mật khẩu không rời khỏi máy chủ.

![Máy khác](bieu-do/H2_8_Sequence_MayKhac.png)

## Muốn sửa thì sửa ở đâu

| Việc cần đổi | File |
|---|---|
| Mức giá | Trang web, mục Thanh toán |
| Công thức tính phí | `src/Shared/SmartParking.Domain/DomainModels/PricingRule.cs` |
| Đặt chỗ, ca, hóa đơn, khách hàng | `src/Server/SmartParking.LocalServer/Linked/LinkedDatabase.*.cs` |
| API nghiệp vụ mở rộng | `src/Server/SmartParking.LocalServer/Linked/LinkedServer.Business.cs` |
| Trang của tài xế | `src/Server/SmartParking.LocalServer/public/ve.html`, `dat-cho.html`, `js/driver/` |
| Quy tắc cấp ô, xe vào/ra | `src/Server/SmartParking.LocalServer/Linked/LinkedDatabase.cs` |
| Thêm API | `src/Server/SmartParking.LocalServer/Linked/LinkedServer.cs` |
| Topic MQTT | `src/Server/SmartParking.LocalServer/Linked/Topics.cs` |
| Bảng dữ liệu | `src/Server/SmartParking.LocalServer/Database/schema_wpf.sql` |
| Trang xe vào, xe ra, ca làm việc trên DesktopApp | `src/Shared/SmartParking.Client/ViewModels/` |
| DesktopApp gọi server | `src/Shared/SmartParking.Client/LocalServerClient.cs` |
| Cổng gửi và nhận MQTT | `src/Device/SmartParking.GateClient/GateConnection.cs` |
| Màu và kiểu nút của app WPF | `src/Shared/SmartParking.Ui/Theme.xaml` |
| Ô đỗ trên DesktopApp | `src/App/SmartParking.DesktopApp/Views/Controls/SlotCard.xaml` |
| Màu của trang web | `src/Server/SmartParking.LocalServer/public/css/base.css` |

Danh sách đầy đủ API và topic nằm trong báo cáo, mục 3.2 và 3.3.
