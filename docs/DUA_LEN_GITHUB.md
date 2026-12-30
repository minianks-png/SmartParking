# Đưa dự án lên GitHub

## Những gì không được đưa lên

`.gitignore` đã chặn sẵn, bạn không cần xóa file trên máy:

| File | Lý do |
|---|---|
| `data/*.sqlite3` | Biển số xe và mật khẩu đã băm. Người tải về sẽ được tạo database mới |
| `data/lan_access.json`, `client_connection.bat` | Mã kết nối vào máy chủ |
| `bin/`, `obj/`, `.vs/`, `publish/` | File sinh ra khi build |

Nên chọn **Private** nếu báo cáo trong `docs/` có tên, mã sinh viên.

## Cách 1: Visual Studio

1. Mở `SmartParking.slnx`.
2. Vào menu **Git > Create Git Repository**.
3. Chọn **GitHub**, đăng nhập, đặt tên `SmartParking`, chọn Private hoặc Public.
4. Bấm **Create and Push**.

Các lần sau: mở **Git Changes**, ghi nội dung thay đổi, chọn **Commit All and Push**.

## Cách 2: dòng lệnh

1. Cài Git: https://git-scm.com/download/win
2. Vào https://github.com/new, đặt tên `SmartParking`. **Không** chọn thêm README, .gitignore hay license, vì dự án đã có.
3. Mở thư mục dự án (thư mục có `SmartParking.slnx`), gõ `cmd` vào thanh địa chỉ rồi nhấn Enter.
4. Lần đầu dùng Git trên máy, khai báo tên và email:

```
git config --global user.name "Ten cua ban"
git config --global user.email "email-github-cua-ban"
```

5. Tạo kho và xem danh sách file sẽ đưa lên:

```
git init -b main
git add .
git status
```

Trong danh sách **không được** có `shared.sqlite3`, `lan_access.json` hay `client_connection.bat`.

6. Đẩy lên, thay `TEN_GITHUB` bằng tên tài khoản của bạn:

```
git commit -m "SmartParking: ban C# hoan chinh"
git remote add origin https://github.com/TEN_GITHUB/SmartParking.git
git push -u origin main
```

Trình duyệt mở ra để đăng nhập GitHub. Các lần sau chỉ cần:

```
git add .
git commit -m "Noi dung da sua"
git push
```

## Đã có kho GitHub từ bản cũ

1. Tải kho về một thư mục riêng: `git clone https://github.com/TEN_GITHUB/TEN_KHO.git`
2. Trong thư mục vừa tải, xóa hết **trừ thư mục ẩn `.git`**, rồi chép toàn bộ dự án mới vào.
3. Chạy `git add -A`, `git status`, `git commit -m "Cap nhat ban moi"`, `git push`.

Nếu bản cũ từng đưa file `.sqlite3` hoặc mật khẩu lên, chúng vẫn còn trong lịch sử. Cách gọn nhất là tạo kho mới và đổi các mật khẩu đó.

## Kiểm tra tự động

Mỗi lần push, GitHub chạy `.github/workflows/build.yml`: build cả dự án trên Windows và chạy kiểm thử. Xem kết quả ở tab **Actions**; dấu xanh là đạt.

## Lỗi thường gặp

| Thông báo | Cách xử lý |
|---|---|
| `remote origin already exists` | `git remote set-url origin https://github.com/TEN_GITHUB/SmartParking.git` |
| `rejected ... fetch first` | Kho trên GitHub đã có file. Chạy `git pull --rebase origin main` rồi `git push` |
| `Repository not found` | Sai tên kho, hoặc đang đăng nhập nhầm tài khoản GitHub |
| `Author identity unknown` | Làm lại bước 4 |
| Lỡ thêm file dữ liệu, chưa push | `git rm --cached data/shared.sqlite3` rồi commit lại |

## Người khác tải về chạy

Bấm **Code > Download ZIP** hoặc `git clone`, cài .NET 10 SDK, mở `1_CHAY_TREN_MAY_NAY.bat`. Đăng nhập bằng tài khoản mẫu `admin` / `123456`.
