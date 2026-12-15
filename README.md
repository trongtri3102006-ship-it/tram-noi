# Trạm Nổi

Trạm Nổi là thanh tiện ích nổi cho Windows. Khi thu gọn, viên thuốc hiển thị giờ và mức pin nếu máy có pin. Rê chuột để mở bảng nhạc, lịch, công cụ và vị trí.

**[Tải TramNoi.exe 1.0](https://github.com/trongtri3102006-ship-it/tram-noi/raw/main/downloads/TramNoi.exe)** · [Mã nguồn trên GitHub](https://github.com/trongtri3102006-ship-it/tram-noi)

![Mục Nhạc trong Trạm Nổi trên Windows](docs/nhac.png)

## Tải và sử dụng

1. Tải **TramNoi.exe** từ liên kết ở đầu trang.
2. Mở tệp trên Windows 10 (phiên bản 2004 trở lên) hoặc Windows 11 có .NET Framework 4.7.2 trở lên. Ứng dụng chạy từ một tệp và không cần trình cài đặt.
3. Rê chuột lên viên thuốc để mở. Dùng hai mũi tên bên hông để đổi mục. Trạm Nổi nhớ mục đã chọn trong phiên hiện tại và về **Nhạc** khi khởi động lại.
4. Mở mục **Vị trí** để chọn màn hình và ghim ở trên giữa, giữa cạnh trái hoặc giữa cạnh phải. Dùng biểu tượng ở khay hệ thống để thoát.

Bản 1.0 chưa ký số. Bạn có thể kiểm tra bản tải bằng lệnh `Get-FileHash .\TramNoi.exe -Algorithm SHA256`.

```text
62AE3F69B0A85F6B0DA0CCA9F364992148667B72C095153A8F1060934064129E
```

## Giao diện và thông báo

- Biểu tượng mạng xuất hiện thoáng qua khi Windows báo có hoặc mất kết nối Internet. Khi kết nối lại, các vạch tín hiệu sáng dần.
- Viên thuốc ẩn khi bộ chuyển cửa sổ Alt+Tab mở. Nếu viên thuốc tự thu gọn vì trình duyệt, đóng hoặc thu nhỏ trình duyệt xuống taskbar sẽ mở lại viên thuốc. Khi chuyển sang ứng dụng khác, bạn có thể rê chuột để mở lại.
- Mở **⋯ → Cài đặt → Độ trong suốt** rồi kéo thanh trượt từ **0% đến 80%** để chỉnh riêng lớp nền. Chữ, ảnh và các nút giữ độ đậm trong chế độ thường và Kính mờ. Chữ nhỏ được làm mịn theo điểm ảnh, màu chữ điều chỉnh theo độ sáng quanh viên thuốc, và mép bo có độ phủ chuyển tiếp để giảm răng cưa. Mức đã chọn được lưu khi đóng hộp thoại. Chọn **Tự động** để dùng mức mặc định theo chế độ Kính mờ. Chế độ tương phản cao của Windows ưu tiên nền mờ đục.

## Ghim lời bài hát

Trong **Nhạc**, mở lời bài hát rồi bấm biểu tượng **ghim** bên phải hàng điều khiển phát nhạc. Viên thuốc giữ kích thước mở rộng khi rời chuột, chuyển cửa sổ hoặc đổi bài. Bấm lại biểu tượng ghim để bật lại tự thu gọn. Lệnh thu gọn và chuyển sang mục khác cũng kết thúc phiên ghim.

## Kính mờ

- **Kính mờ** dùng nền tối hơi trong, viền phản sáng theo con trỏ và màu viền lấy từ ảnh bìa. Nền được cắt theo các góc bo khi mở rộng, thu gọn và đặt ở mép màn hình.
- Bật trong **⋯ → Cài đặt → Kính mờ** hoặc từ menu ở khay hệ thống. Chế độ tương phản cao của Windows sẽ tạm tắt hiệu ứng kính.

## Tiện ích

- Khi thả tệp lên viên thuốc, Trạm Nổi lưu lối tắt và mở **Khay tệp** ngay trong viên thuốc. Chọn tệp để mở hoặc bấm **Quản lý khay**.
- Bấm **Hẹn giờ** trong **Hôm nay** để điều khiển bộ đếm ngay trong viên thuốc. Khi tự thu nhỏ, bộ đếm tiếp tục chạy. Rê chuột vào lại để mở đúng chức năng vừa dùng. Bấm **Quay lại** để về mục chính.
- Tùy chọn **⋯ → Cài đặt → Khởi động cùng Windows** vẫn có trong menu viên thuốc và khay hệ thống. Tùy chọn mặc định tắt.

## Tính năng

- **Nhạc** đọc bài đang phát, ảnh bìa và tiến độ khi ứng dụng hoặc trình duyệt cung cấp chúng cho Windows. Mở nút lời bài hát để kéo dài viên thuốc. Trong **⋯ → Cài đặt** có tùy chọn mở tệp nhạc, mở tệp `.lrc`, tìm lại lời và bật hoặc tắt tự tìm lời.
- **Vị trí** thu gọn viên thuốc về một phần mép khi trình duyệt đang ở phía trước hoặc khi bật thu nhỏ thủ công. Rê chuột vào phần mép còn thấy để mở lại.
- **Hôm nay**, **Lịch** và **Công cụ** có hẹn giờ, đồng hồ bấm giờ, theo dõi lượng nước, việc cần làm, khay tệp và công cụ đọc chữ từ ảnh.
- Trạm Nổi báo thay đổi âm lượng và trạng thái sạc. Mức pin chỉ hiện khi Windows nhận được dữ liệu pin.

## Dữ liệu trên máy

Ứng dụng lưu cài đặt và dữ liệu tiện ích ở `%LOCALAPPDATA%\TramNoi`. Khi sử dụng các tính năng tương ứng, ứng dụng có thể gửi thông tin bài hát đến LRCLIB, truy xuất ảnh bìa từ máy chủ ảnh YouTube và tra cứu thời tiết qua Open-Meteo. Có thể bật hoặc tắt tự tìm lời trong **Cài đặt**.

## Biên dịch

Bạn có thể lấy mã nguồn từ nút **Code → Download ZIP** trên GitHub hoặc chạy `git clone https://github.com/trongtri3102006-ship-it/tram-noi.git`.

Cài [.NET SDK](https://dotnet.microsoft.com/download/dotnet), [.NET Framework 4.7.2 Developer Pack](https://dotnet.microsoft.com/download/dotnet-framework/net472) và [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) từ phiên bản 10.0.19041.0 có tệp `Windows.winmd`. Giải nén mã nguồn, mở PowerShell trong thư mục vừa giải nén và chạy:

```powershell
.\build.ps1
```

Tệp thực thi nằm tại `build\TramNoi.exe`. Lệnh `.\build.ps1 -Test` chạy các bộ kiểm tra cho vị trí, chuyển cảnh, menu, màu ảnh bìa, âm lượng và trạng thái sạc. Chạy kiểm tra trong phiên Windows có giao diện đồ họa.

- `src/` chứa mã C# WinForms và phần tích hợp Windows.
- `assets/` chứa biểu tượng ứng dụng.
- `tests/` chứa kiểm thử và công cụ kiểm tra tích hợp Windows.

## Phát hành phiên bản mới

Biên dịch và chạy kiểm thử, cập nhật phiên bản và SHA-256, rồi đăng tệp `TramNoi.exe` cùng gói ZIP chứa README, script biên dịch, mã nguồn, biểu tượng và kiểm thử. Mở liên kết tải trong một phiên trình duyệt chưa đăng nhập để kiểm tra quyền tải công khai.
