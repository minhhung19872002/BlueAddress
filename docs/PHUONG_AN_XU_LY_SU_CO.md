# Phương án xử lý sự cố

> Tham chiếu: Nghị định 85/2016/NĐ-CP, Thông tư 12/2022/TT-BTTTT (ứng cứu sự cố), Quyết định 05/2017/QĐ-TTg về hệ thống phương án ứng cứu khẩn cấp.
> Các mục *[Chủ đầu tư điền]* bổ sung theo tổ chức thực tế.

## 1. Tổ chức

| Vai trò | Trách nhiệm | Người phụ trách |
|---|---|---|
| Trưởng nhóm ứng cứu | Quyết định cô lập, phục hồi, thông báo | *[Chủ đầu tư điền]* |
| Quản trị hệ thống | Theo dõi giám sát, thực hiện các bước kỹ thuật | *[Chủ đầu tư điền]* |
| Nhà thầu hỗ trợ | Phân tích lỗi ứng dụng, vá lỗi, hỗ trợ phục hồi | Công ty TNHH Kỹ thuật Công nghệ Bluestar |
| Đầu mối ATTT tỉnh | Tiếp nhận báo cáo sự cố nghiêm trọng | *[Sở/Trung tâm ATTT tỉnh]* |

## 2. Phát hiện

| Nguồn | Dấu hiệu |
|---|---|
| **Quản trị → Giám sát hệ thống** | Thành phần "Lỗi" / "Suy giảm": CSDL, PostGIS, MinIO, OSRM, Hangfire, bản sao lưu > 26 giờ, ổ đĩa < 10% |
| `GET /health/ready` (giám sát ngoài, vd. Uptime Kuma) | Mã khác 200 |
| Đo lường phía trình duyệt | Lỗi JavaScript tăng, thời gian tải bản đồ P95 tăng, nhiều lần chuyển nền dự phòng |
| **Nhật ký hệ thống** | Đăng nhập sai liên tục, khóa tài khoản hàng loạt, xem CCCD bất thường, xuất dữ liệu số lượng lớn, phục hồi/xóa sao lưu ngoài kế hoạch |
| Người dùng phản ánh | Không đăng nhập được, chậm, sai dữ liệu |

## 3. Phân loại và thời gian xử lý mục tiêu

| Mức | Ví dụ | Phản hồi | Khắc phục |
|---|---|---|---|
| 1 – Nghiêm trọng | Mất dữ liệu, lộ dữ liệu cá nhân, máy chủ bị chiếm quyền, ngừng toàn bộ | 30 phút | 4 giờ (phục hồi từ bản sao lưu) |
| 2 – Cao | API/CSDL ngừng, không đăng nhập được | 1 giờ | 8 giờ |
| 3 – Trung bình | Một chức năng lỗi (bản đồ nền, chỉ đường, xuất PDF, ký số) | 4 giờ | 2 ngày làm việc |
| 4 – Thấp | Lỗi giao diện, chậm cục bộ | 1 ngày | theo đợt cập nhật |

## 4. Quy trình chung
1. **Tiếp nhận, ghi nhận**: thời điểm, hiện tượng, người phát hiện (mẫu ở mục 7).
2. **Đánh giá, phân loại** theo mục 3; mức 1 báo ngay trưởng nhóm và đầu mối ATTT tỉnh.
3. **Ngăn chặn**: cô lập (tắt truy cập Internet ở nginx, khóa tài khoản, thu hồi khóa API) trước khi xử lý.
4. **Xử lý, khắc phục** theo kịch bản mục 5.
5. **Phục hồi và kiểm tra**: `/health/ready`, đăng nhập, số hồ sơ trên Bảng điều khiển, mở hồ sơ có ảnh, chạy `e2e` (nếu có thời gian).
6. **Báo cáo, rút kinh nghiệm** trong 5 ngày làm việc.

## 5. Kịch bản xử lý

### 5.1. API không phản hồi / lỗi 502
```bash
docker compose ps                     # api có "unhealthy"/"restarting"?
docker compose logs --tail=300 api    # xem lỗi khởi động (thiếu biến môi trường, không kết nối CSDL…)
docker compose restart api
```
API từ chối khởi động khi `JWT_SIGNING_KEY`/`PII_KEY` thiếu hoặc yếu (thông báo rõ trong log) → sửa `.env`.

### 5.2. Sau khi nâng cấp hệ thống lỗi
`deploy/deploy.sh` tự quay lui nếu `/health/ready` không đạt trong 5 phút. Quay lui thủ công: `./deploy/deploy.sh <IMAGE_TAG cũ>`; nếu migration không tương thích → phục hồi bản sao lưu `*_pre-upgrade` (`SAO_LUU_PHUC_HOI.md`).

### 5.3. CSDL lỗi / hỏng dữ liệu / xóa nhầm
1. Xác định thời điểm sự cố qua **Nhật ký hệ thống** (người, đối tượng, giá trị cũ/mới).
2. Sửa ít dữ liệu: khôi phục từng trường theo nhật ký (giá trị cũ); hồ sơ xóa mềm khôi phục được (`is_deleted`).
3. Hỏng diện rộng: **Sao lưu, phục hồi** → chọn bản trước thời điểm sự cố → phục hồi 2 bước (tự tạo bản `PreRestore` của trạng thái hiện tại).
4. Dữ liệu nhập sau bản sao lưu: nhập lại từ phiếu giấy/app (hàng đợi trên điện thoại chưa đồng bộ vẫn còn), hoặc trích từ bản `PreRestore`.

### 5.4. Ổ đĩa đầy
```bash
df -h; docker system df
docker image prune -f; docker builder prune -f
```
Giảm số bản sao lưu giữ lại (`Backup:KeepDaily`), chuyển bản cũ ra lưu trữ ngoài; dọn đo lường cũ (job `telemetry-cleanup` tự chạy hằng ngày).

### 5.5. Nghi ngờ tấn công / lộ dữ liệu cá nhân (mức 1)
1. Cô lập: chặn truy cập Internet (`docker compose stop nginx`) hoặc giới hạn IP quản trị.
2. Giữ bằng chứng: sao chép `docker compose logs`, log nginx, xuất **Nhật ký hệ thống** (Excel) trước khi sửa.
3. Thu hồi: đổi `JWT_SIGNING_KEY` (vô hiệu mọi phiên), khóa tài khoản nghi vấn, thu hồi/đổi khóa **API tích hợp LGSP**, đổi mật khẩu quản trị.
4. Không đổi `PII_KEY` khi chưa có kế hoạch mã hóa lại (đổi khóa làm mất khả năng đọc CCCD/SĐT đã lưu).
5. Nếu lộ dữ liệu cá nhân: thông báo theo Điều 23 Nghị định 13/2023 (trong 72 giờ tới cơ quan chuyên trách) *[Chủ đầu tư thực hiện]*.
6. Vá lỗ hổng → kiểm tra → mở lại truy cập.

### 5.6. Chức năng phụ trợ lỗi (mức 3)
| Hiện tượng | Xử lý |
|---|---|
| Bản đồ nền không hiển thị | Hệ thống tự chuyển nền dự phòng; đổi nhà cung cấp/khóa tại **Cấu hình hệ thống** (QT-09) |
| Chỉ đường lỗi | OSRM: `docker compose --profile osrm up -d osrm`; chưa có dữ liệu → `tools/osrm/prepare.sh` |
| Ký số từ xa lỗi | Kiểm tra `SIGNING_REMOTE_URL`; tạm ký bằng USB token và tải bản đã ký lên hồ sơ |
| Ảnh không tải | MinIO: `docker compose logs minio`, kiểm tra dung lượng |
| App không đồng bộ | Kiểm tra `/health` từ điện thoại; dữ liệu vẫn nằm trong hàng đợi trên máy, không xóa app |

### 5.7. Mất máy chủ
Cài máy chủ mới theo `TRIEN_KHAI.md` (≤ 1 giờ) với cùng `PII_KEY`, phục hồi bản sao lưu mới nhất từ lưu trữ ngoài (`SAO_LUU_PHUC_HOI.md` mục 5), trỏ lại tên miền.

## 6. Diễn tập
- Hằng tuần: kiểm tra kết quả thử nghiệm phục hồi tự động.
- Hằng quý: diễn tập kịch bản 5.3 và 5.7 trên máy chủ dự phòng, ghi biên bản.

## 7. Mẫu ghi nhận sự cố

| Mục | Nội dung |
|---|---|
| Mã sự cố / thời điểm phát hiện | |
| Người phát hiện, kênh tiếp nhận | |
| Hiện tượng, phạm vi ảnh hưởng | |
| Mức độ (1–4) | |
| Biện pháp ngăn chặn, khắc phục đã làm (thời điểm, người làm) | |
| Thời điểm khôi phục dịch vụ | |
| Nguyên nhân gốc | |
| Đề xuất phòng ngừa | |
