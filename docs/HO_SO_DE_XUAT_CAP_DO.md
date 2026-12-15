# Khung thuyết minh hồ sơ đề xuất cấp độ an toàn hệ thống thông tin

> Căn cứ: Luật An toàn thông tin mạng 2015; **Nghị định 85/2016/NĐ-CP** về bảo đảm an toàn hệ thống thông tin theo cấp độ;
> **Thông tư 12/2022/TT-BTTTT** hướng dẫn chi tiết Nghị định 85; TCVN 11930:2017 (yêu cầu cơ bản về an toàn HTTT theo cấp độ);
> **Nghị định 13/2023/NĐ-CP** về bảo vệ dữ liệu cá nhân.
>
> **Cấp độ do chủ đầu tư xác định** và cơ quan có thẩm quyền thẩm định. Tài liệu này là khung thuyết minh do nhà thầu chuẩn bị sẵn;
> các mục *[Chủ đầu tư điền]* cần bổ sung theo thực tế triển khai.

## 1. Thông tin chung

| Mục | Nội dung |
|---|---|
| Tên hệ thống | Hệ thống quản lý số nhà và địa chỉ số BlueAddress |
| Chủ quản hệ thống | *[UBND tỉnh/xã — Chủ đầu tư điền]* |
| Đơn vị vận hành | *[Chủ đầu tư điền]* |
| Phạm vi | Phường Tân An (mở rộng nhiều xã/phường trên cùng hệ thống theo `CommuneId`) |
| Người dùng | Cán bộ địa chính, kiểm tra, lãnh đạo, khảo sát, thi công (nội bộ, ≈ 50); người dân tra cứu công khai (không đăng nhập) |
| Vị trí đặt | Máy chủ của chủ đầu tư / trung tâm dữ liệu tỉnh (§17.2) |

## 2. Mô tả hệ thống

### 2.1. Chức năng
Quản lý hồ sơ số nhà (lập, cập nhật, duyệt nhiều bước, lịch sử), danh mục đơn vị hành chính/tuyến đường, bản đồ số, quy tắc đánh số và gợi ý số, phương án đánh số, khảo sát/thi công hiện trường (app di động ngoại tuyến), biển số nhà, hồ sơ hành chính + giấy chứng nhận ký số, báo cáo, cổng tra cứu công khai, API tích hợp LGSP/CSDL quốc gia về dân cư.

### 2.2. Kiến trúc và phân vùng mạng
| Vùng | Thành phần | Ghi chú |
|---|---|---|
| Biên (DMZ) | nginx reverse proxy | Cổng 443 duy nhất ra Internet (80 chỉ chuyển hướng), TLS 1.2+, HSTS, CSP, rate limit |
| Ứng dụng | API .NET 10, web/portal tĩnh, PWA | Mạng docker nội bộ, không công bố cổng |
| Dữ liệu | PostgreSQL 16 + PostGIS, MinIO | Không công bố cổng; chỉ API truy cập |
| Quản trị | SSH bằng khóa từ IP quản trị | *[Chủ đầu tư điền: VPN/bastion]* |

### 2.3. Thông tin xử lý
| Loại | Ví dụ | Phân loại |
|---|---|---|
| Dữ liệu địa chỉ | số nhà, tuyến, tọa độ | Công khai một phần (cổng tra cứu, 9 trường) |
| Dữ liệu cá nhân cơ bản (NĐ 13/2023) | họ tên chủ hộ, CCCD, số điện thoại, ảnh nhà | Nội bộ; CCCD/SĐT mã hóa AES-256-GCM |
| Hồ sơ hành chính | đơn đề nghị, GCN đã ký số | Nội bộ |
| Nhật ký | thao tác, đăng nhập, xem PII | Nội bộ, chỉ quản trị |

## 3. Đề xuất cấp độ

Theo Điều 7–11 Nghị định 85/2016, hệ thống xử lý thông tin **riêng, cá nhân** của người sử dụng, phục vụ hoạt động nội bộ và cung cấp dịch vụ công trực tuyến (tra cứu, phản ánh).
Nhà thầu **đề xuất tham khảo: Cấp độ 2** (HTTT phục vụ hoạt động nội bộ của cơ quan, có xử lý thông tin cá nhân; khi bị phá hoại gây tổn hại tới quyền và lợi ích hợp pháp của tổ chức, cá nhân).
Nếu hệ thống kết nối vào CSDL quốc gia về dân cư hoặc phục vụ toàn tỉnh với số lượng lớn dữ liệu cá nhân, chủ đầu tư cân nhắc **Cấp độ 3**.
*[Chủ đầu tư quyết định cấp độ — điền căn cứ.]*

## 4. Phương án bảo đảm an toàn (đáp ứng TCVN 11930:2017 / TT 12/2022)

### 4.1. Bảo đảm an toàn mạng
- Chỉ mở 443/80; PostGIS/MinIO không công bố cổng (`docker-compose.yml`).
- Rate limit hai lớp: nginx (`limit_req`) và API (đăng nhập 20/phút/IP, công khai 60/phút, gửi phản ánh, API tích hợp 600/phút/khóa).
- Header bảo mật: HSTS, CSP không `unsafe-inline` cho script, X-Frame-Options DENY, nosniff, Referrer-Policy, Permissions-Policy; ẩn header `Server`.
- *[Chủ đầu tư: tường lửa biên, IPS/WAF của trung tâm dữ liệu.]*

### 4.2. Bảo đảm an toàn máy chủ
- Ubuntu LTS, cập nhật bảo mật tự động (`unattended-upgrades`), SSH chỉ khóa công khai, tắt root.
- Container chạy người dùng không phải root (`USER $APP_UID`), image tối giản, quét lỗ hổng gói trong CI (`dotnet list package --vulnerable`, `npm audit`).

### 4.3. Bảo đảm an toàn ứng dụng
| Yêu cầu | Thực hiện | Vị trí |
|---|---|---|
| Xác thực | Mật khẩu băm PBKDF2/Identity, chính sách độ mạnh, khóa tài khoản sau N lần sai, access token JWT ngắn hạn, refresh token xoay vòng + phát hiện dùng lại (thu hồi cả chuỗi) | QT-01 |
| Chống CSRF | Refresh token cookie HttpOnly SameSite=Strict + bắt buộc header `X-BA-Client` | `AuthController` |
| Phân quyền | RBAC theo quyền chi tiết + phạm vi dữ liệu theo địa bàn (global query filter) — kiểm tra tại API | QT-04..06, `MA_TRAN_PHAN_QUYEN.md` |
| Nhật ký | Mọi thay đổi dữ liệu (giá trị cũ/mới), đăng nhập, xem PII, xuất dữ liệu, sao lưu/phục hồi; PII bị che | QT-07 |
| Kiểm tra đầu vào | FluentValidation, ProblemDetails không lộ stack trace, giới hạn kích thước tệp, kiểm tra ảnh thật (SkiaSharp decode) | |
| Bí mật | Biến môi trường, không commit; API từ chối khởi động với khóa yếu/mẫu | `SecurityGuard` |
| API tích hợp | API key / OAuth2 client credentials, scope, băm SHA-256 khóa bí mật, nhật ký gọi, không trả PII | §18 |

### 4.4. Bảo đảm an toàn dữ liệu
- Mã hóa đường truyền TLS; mã hóa CCCD/SĐT khi lưu (AES-256-GCM) + HMAC để tìm chính xác; khóa tách biệt khỏi CSDL và bản sao lưu.
- Bảo vệ dữ liệu cá nhân (NĐ 13/2023): che PII ở danh sách/chi tiết/xuất tệp/nhật ký; quyền `house.view_pii` riêng, mỗi lần xem ghi nhật ký `ViewPii`; cổng công khai chỉ 9 trường không PII, `noindex`.
- Sao lưu hằng ngày, giữ 14 ngày + 8 tuần, thử nghiệm phục hồi tự động hằng tuần (`SAO_LUU_PHUC_HOI.md`).

### 4.5. Quản lý vận hành
- Giám sát: `/health`, `/health/ready`, màn hình Giám sát hệ thống (CSDL, PostGIS, MinIO, OSRM, Hangfire, tuổi bản sao lưu, dung lượng đĩa, lỗi phía trình duyệt).
- CI/CD có kiểm thử tự động và quay lui (`TRIEN_KHAI.md`).
- Xử lý sự cố: `PHUONG_AN_XU_LY_SU_CO.md`.
- *[Chủ đầu tư: quy chế ATTT, phân công cán bộ phụ trách, kế hoạch kiểm tra đánh giá định kỳ, diễn tập.]*

## 5. Phụ lục cần chủ đầu tư bổ sung
1. Sơ đồ mạng thực tế tại trung tâm dữ liệu.
2. Danh sách thiết bị bảo mật (tường lửa, IPS, WAF, phòng chống mã độc).
3. Quy chế bảo đảm ATTT của đơn vị; quyết định phân công.
4. Kết quả kiểm tra, đánh giá ATTT trước khi đưa vào vận hành (kiểm thử xâm nhập).
