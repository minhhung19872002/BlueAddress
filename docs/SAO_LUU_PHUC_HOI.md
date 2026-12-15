# Sao lưu và phục hồi (§17.5)

## 1. Nội dung một bản sao lưu

Mỗi bản là một thư mục `{Backup:Dir}/{yyyyMMdd-HHmmss}_{Loại}` gồm:

| Tệp | Nội dung |
|---|---|
| `db.dump` | `pg_dump -Fc --no-owner --exclude-schema=hangfire` — toàn bộ dữ liệu nghiệp vụ (không gồm hàng đợi job) |
| `files.zip` | Toàn bộ đối tượng MinIO (ảnh hồ sơ, ảnh biển, tệp hồ sơ hành chính, chứng thư ký số demo) |
| `manifest.json` | Thời điểm, loại, số hồ sơ nhà, migration hiện tại, SHA-256 của `db.dump` |

Loại: `Daily` (01:00 hằng ngày), `Weekly` (bản chạy ngày Chủ nhật), `Manual` (bấm "Sao lưu ngay"), `PreRestore` (tự tạo trước mỗi lần phục hồi), `DemoBaseline` (mốc dữ liệu demo).

**Giữ lại**: 14 bản ngày, 8 bản tuần, 10 bản thủ công / trước phục hồi (cấu hình `Backup:KeepDaily`, `Backup:KeepWeekly`). Bản cũ hơn tự xóa sau mỗi lần sao lưu.

> Khóa `PII_KEY` **không** nằm trong bản sao lưu. Phục hồi sang máy chủ khác phải dùng cùng `PII_KEY` thì mới đọc được CCCD/SĐT.

## 2. Lịch tự động (Hangfire, giờ Việt Nam)

| Job | Lịch mặc định | Cấu hình |
|---|---|---|
| `backup` | 01:00 hằng ngày | `Jobs:BackupCron` |
| `restore-test` | 03:00 Chủ nhật | `Jobs:RestoreTestCron` |
| `telemetry-cleanup` | 02:30 hằng ngày (đo lường > 90 ngày, nhật ký gọi API > 180 ngày) | cố định |

Theo dõi tại **Quản trị → Sao lưu, phục hồi** và **Giám sát hệ thống** (cảnh báo "Suy giảm" nếu bản sao lưu gần nhất cũ hơn 26 giờ).

## 3. Màn hình quản trị (quyền `system.backup.manage`)

- **Sao lưu ngay** — tạo bản `Manual`.
- **Tải về** — `db.dump`, `files.zip` hoặc `manifest.json` (lưu ra ổ ngoài / máy khác theo quy chế 3-2-1).
- **Thử nghiệm phục hồi** — khôi phục bản mới nhất vào CSDL tạm `blueaddress_restoretest`, đếm số nhà/tuyến/người dùng, kiểm tra PostGIS rồi xóa CSDL tạm. Kết quả lưu vào lịch sử (vd. *"Thành công: 3985 nhà, 31 tuyến, 8 người dùng, PostGIS 3.4 (23,5 giây)"*).
- **Phục hồi** — xác nhận 2 bước:
  1. Bấm *Phục hồi* → hệ thống cấp mã xác nhận hiệu lực 5 phút, gắn với người dùng.
  2. Gõ **chính xác tên bản sao lưu** → *Phục hồi*. Hệ thống tạo bản `PreRestore`, thay toàn bộ dữ liệu bằng `pg_restore --clean --single-transaction` (lỗi giữa chừng = hoàn tác, dữ liệu cũ còn nguyên), chép lại tệp MinIO, chạy migration nếu bản sao lưu cũ hơn mã nguồn, giữ nguyên lịch sử sao lưu và ghi nhật ký `Restore`.
- **Xóa** — xóa bản sao lưu (ghi nhật ký).

Kỹ thuật: các mục `EXTENSION`/`SCHEMA` được lọc khỏi danh mục khôi phục (`pg_restore -l` → `-L`) để **không tạo lại extension PostGIS** — tạo lại sẽ đổi OID kiểu `geometry` và làm hỏng kết nối đang mở.

## 4. Dòng lệnh (khi giao diện không dùng được)

Chạy trong thư mục triển khai (có `docker-compose.yml`, `.env`):

```bash
./tools/backup/backup.sh [nhãn]                               # → backups/<thời điểm>_<nhãn>/{db.dump,files.tar.gz,manifest.json}
./tools/backup/restore.sh backups/20261215-010000_Daily       # hỏi gõ tên bản để xác nhận
```
Windows Server: `./tools/backup/backup.ps1 -Label manual`, `./tools/backup/restore.ps1 backups\20261215-010000_Daily`.

Script phục hồi: kiểm tra SHA-256 theo manifest → sao lưu an toàn `pre-restore` → dừng API → `pg_restore` (cùng bộ lọc extension) → giải nén tệp vào MinIO → khởi động API (tự migrate).

Phục hồi bản tải về từ giao diện (`files.zip`) bằng dòng lệnh: giải nén `files.zip` thành thư mục `blueaddress/` rồi nén lại `tar -czf files.tar.gz blueaddress`, hoặc dùng màn hình quản trị.

## 5. Phục hồi sang máy chủ mới (sự cố mất máy chủ)

1. Cài đặt theo `TRIEN_KHAI.md` với **cùng** `PII_KEY` và `JWT_SIGNING_KEY` (JWT có thể đổi — người dùng phải đăng nhập lại).
2. `docker compose up -d postgis minio api` → chờ API tạo CSDL trống.
3. Chép thư mục bản sao lưu vào `backups/` rồi chạy `./tools/backup/restore.sh backups/<bản>`.
4. Kiểm tra: đăng nhập, số hồ sơ trên Bảng điều khiển khớp `manifest.json` (`houses`), mở vài hồ sơ có ảnh.

## 6. Kiểm tra định kỳ (khuyến nghị)

| Tần suất | Việc |
|---|---|
| Hằng ngày | Xem trạng thái bản sao lưu đêm trên Giám sát hệ thống |
| Hằng tuần | Xem kết quả thử nghiệm phục hồi tự động; tải 1 bản ra lưu trữ ngoài |
| Hằng quý | Diễn tập phục hồi sang máy chủ dự phòng theo mục 5, ghi biên bản |
