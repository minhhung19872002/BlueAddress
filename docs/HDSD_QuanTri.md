# Hướng dẫn sử dụng — Quản trị hệ thống

Vai trò: **Quản trị viên** (tài khoản demo `admin`). Menu **Quản trị hệ thống**.

## 1. Người dùng (QT-03)
![Người dùng](images/hdsd/qt-nguoi-dung.png)

- **Thêm người dùng**: tên đăng nhập, họ tên, phòng ban, vai trò (nhiều), **phạm vi dữ liệu** (toàn hệ thống / xã-phường / khu phố — QT-06).
- **Khóa / mở khóa**, **đặt lại mật khẩu** (người dùng phải đổi ở lần đăng nhập kế tiếp); **Nhập từ Excel** để tạo nhiều tài khoản.
- Tài khoản bị khóa tự động sau số lần đăng nhập sai cấu hình ở **Cấu hình hệ thống**.

## 2. Vai trò và phân quyền (QT-04, QT-05)
![Vai trò](images/hdsd/qt-vai-tro.png)

- Mỗi vai trò là một tập quyền chi tiết theo nhóm chức năng; tick / bỏ tick rồi **Lưu**. Thay đổi có hiệu lực từ lần gọi API kế tiếp của người dùng.
- Vai trò hệ thống không xóa được. Ma trận đầy đủ: `docs/MA_TRAN_PHAN_QUYEN.md`.
- Quyền nhạy cảm: `house.view_pii` (xem CCCD/SĐT đầy đủ — mỗi lần xem ghi nhật ký), `house.review.approve/sign`, `system.backup.manage`.

## 3. Cấu hình hệ thống (QT-08, QT-09)
![Cấu hình](images/hdsd/qt-cau-hinh.png)

Các nhóm cấu hình:
- **Đơn vị & nhận diện**: tên đơn vị, tỉnh, tên hệ thống, địa chỉ cổng tra cứu công khai (dùng trong mã QR trên biển).
- **Bản đồ (QT-09)**: khóa dịch vụ bản đồ nền (web, mobile), nền giao thông, nền vệ tinh, nền dự phòng (tự chuyển khi > 30% ô lỗi trong 10 giây), lớp điểm quan tâm, nhà cung cấp chỉ đường, điểm xuất phát mặc định.
- **Quy tắc đánh số**: bên số lẻ mặc định, kiểu số phụ (`15A` hoặc `15/1`), thời hạn cho phép sửa số (giờ), bán kính tra cứu lân cận, ngưỡng độ chính xác GPS, ngưỡng nhà xa tuyến, loại ảnh bắt buộc.
- **Bảo mật**: số lần đăng nhập sai tối đa, thời gian khóa tạm.
- **Hồ sơ hành chính & mẫu in**: thời hạn giải quyết, tiêu đề giấy chứng nhận, cơ quan cấp, chức danh và họ tên người ký, khổ tem QR.

## 4. Nhật ký hệ thống (QT-07)
![Nhật ký](images/hdsd/qt-nhat-ky.png)

Lọc theo người dùng, loại đối tượng, hành động, từ khóa/mã đối tượng; bấm một dòng để xem giá trị cũ → mới từng trường (CCCD/SĐT luôn bị che). **Xuất Excel** để lưu trữ.

## 5. Giám sát hệ thống (QT-10)
![Giám sát](images/hdsd/qt-giam-sat.png)

- Trạng thái: CSDL, PostGIS, MinIO, OSRM, Hangfire, bản sao lưu gần nhất, dung lượng đĩa. "Suy giảm" là cảnh báo, "Lỗi" cần xử lý ngay (`PHUONG_AN_XU_LY_SU_CO.md`).
- Thông tin máy chủ, phiên bản, dung lượng CSDL, số bản ghi.
- Đo lường từ trình duyệt người dùng: lỗi JavaScript theo ngày, thời gian tải bản đồ (trung bình, P95), số lần chuyển nền dự phòng; lỗi thường gặp nhất.

## 6. Sao lưu, phục hồi (§17.5)
![Sao lưu](images/hdsd/qt-sao-luu.png)

**Sao lưu ngay**, **Thử nghiệm phục hồi**, **Tải về**, **Phục hồi** (xác nhận 2 bước: gõ đúng tên bản sao lưu), **Xóa**. Chi tiết: `SAO_LUU_PHUC_HOI.md`.

## 7. API tích hợp LGSP (§18)
![API tích hợp](images/hdsd/qt-api-tich-hop.png)

1. **Cấp khóa mới** → tên hệ thống kết nối, phạm vi (đọc địa chỉ, tuyến, đơn vị hành chính, biến động).
2. Hộp thoại hiện **client_id**, **client_secret** và **API key** *một lần duy nhất* — gửi cho đơn vị kết nối qua kênh an toàn.
3. **Đổi khóa bí mật** khi nghi lộ; **Ngừng sử dụng** để chặn ngay.
4. Tab **Nhật ký gọi API**: thời điểm, hệ thống, đường dẫn, mã kết quả, thời gian xử lý. Tab **Hướng dẫn kết nối** có ví dụ `curl`. Tài liệu: `API.md`.

## 8. Chế độ trình diễn
Khi máy chủ chạy `ASPNETCORE_ENVIRONMENT=Demo`, thanh tiêu đề có nút **Đặt lại dữ liệu demo** (quyền cấu hình/sao lưu): khôi phục toàn bộ dữ liệu về mốc seed trong < 30 giây.
