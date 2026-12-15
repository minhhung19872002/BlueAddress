# PROMPT CHO CLAUDE CODE — XÂY DỰNG PHẦN MỀM QUẢN LÝ SỐ NHÀ "BlueAddress"

> Đưa toàn bộ file này cho Claude Code (đặt vào thư mục gốc repo với tên `SPEC.md`, rồi bảo: *"Đọc SPEC.md và build theo đúng thứ tự Giai đoạn ở Mục 14. Làm xong giai đoạn nào thì chạy test, commit, rồi báo tôi."*).

---

## 0. Bối cảnh và mục tiêu

Bạn là kỹ sư full-stack chính của Công ty TNHH Kỹ thuật Công nghệ Bluestar. Nhiệm vụ: xây dựng **sản phẩm phần mềm quản lý số nhà hoàn chỉnh, chạy được thật**, tên sản phẩm **BlueAddress – Hệ thống quản lý số nhà và địa chỉ số** (app Android: "BlueAddress Hiện trường"; cổng công khai: "Tra cứu số nhà"), để dự thầu gói *"Xây dựng cơ sở dữ liệu, phần mềm quản lý số nhà và thu thập dữ liệu, đánh số nhà trên địa bàn phường Tân An, tỉnh Tây Ninh"* và bán lại cho các xã/phường khác.

Yêu cầu cốt lõi của hồ sơ mời thầu:
- Phần mềm phải **hoàn thiện và vận hành được trước ngày đóng thầu**.
- Phải **trình diễn trực tiếp** 14 tình huống (Mục 13), dùng bộ dữ liệu giả lập do bên mời thầu cung cấp, tối đa 90 phút. Tổ chuyên gia có thể yêu cầu **thao tác ngẫu nhiên** để kiểm tra chức năng là thật.
- Không đạt ≥14/20 điểm trình diễn thì bị loại.

=> **Ưu tiên số 1: mọi chức năng phải chạy thật end-to-end, không mock UI, không dữ liệu cứng.** Ưu tiên số 2: nhập được bất kỳ file Excel/CSV/GeoJSON nào của bên mời thầu qua wizard ánh xạ cột (vì họ sẽ đưa dữ liệu của họ).

Căn cứ pháp lý nghiệp vụ: Thông tư 08/2024/TT-BXD (sửa đổi, bổ sung bởi Thông tư 09/2025/TT-BXD) về đánh số và gắn biển số nhà; Công văn 9537/BXD-QLN ngày 07/9/2025 về chia sẻ dữ liệu số nhà với CSDL quốc gia về dân cư; Nghị định 13/2023/NĐ-CP (bảo vệ dữ liệu cá nhân); Nghị định 85/2016/NĐ-CP (cấp độ ATTT). Mọi quy tắc nghiệp vụ dễ thay đổi (quy tắc chẵn/lẻ, cách đặt số phụ, mẫu giấy chứng nhận) phải **cấu hình được**, không hard-code.

Mỗi chức năng trong SPEC có mã (QT-01, HS-03…) trùng với mã trong Chương V hồ sơ mời thầu. **Giữ nguyên các mã này** trong code comment, tên test và tài liệu để đối chiếu khi trình diễn.

---

## 1. Stack công nghệ

| Lớp | Công nghệ |
|---|---|
| Backend API | **.NET 10 (LTS)**, ASP.NET Core Web API, Clean Architecture (Domain / Application / Infrastructure / Api), MediatR + FluentValidation |
| ORM / CSDL | **PostgreSQL 16 + PostGIS 3.4**, EF Core + Npgsql + **NetTopologySuite** (kiểu `Point`, `LineString`, `Polygon`, SRID 4326) |
| Lưu file | **MinIO** (S3-compatible), triển khai cùng docker-compose, dữ liệu nằm trên máy chủ chủ đầu tư |
| Background jobs | **Hangfire** (PostgreSQL storage): nhắc việc, rà soát quá hạn, sao lưu hằng ngày |
| Xuất file | **ClosedXML** (Excel), **QuestPDF** (PDF báo cáo, giấy chứng nhận), QRCoder (mã QR) |
| Web quản trị | **React 18 + Vite + TypeScript**, **Ant Design 5** (giao diện tiếng Việt, theme sáng/tối), TanStack Query, React Router, Zustand, react-hook-form + zod |
| Bản đồ web | **MapLibre GL JS** (cluster, GeoJSON source), Turf.js; chỉnh sửa hình học bằng `@mapbox/mapbox-gl-draw` (tương thích MapLibre) hoặc `terra-draw` |
| Chỉ đường | **OSRM** self-host (container `osrm/osrm-backend`, dữ liệu `vietnam-latest.osm.pbf` từ Geofabrik, profile car + foot). Lớp trừu tượng `IRoutingProvider` để đổi sang VietMap / Google khi có khóa |
| Cổng tra cứu công khai | Ứng dụng React riêng (`portal/`), build tách biệt, **không chứa code quản trị** |
| App hiện trường | **Flutter 3.x**: build **Android (APK/AAB)** + **Web PWA** (cho iOS). Offline bằng **drift (SQLite)**, bản đồ `flutter_map`, quét QR `mobile_scanner`, GPS `geolocator`, ảnh `image_picker` + nén `flutter_image_compress`, state `riverpod`, HTTP `dio` |
| Triển khai | **Docker Compose** + **Nginx** reverse proxy (HTTPS/TLS), GitHub Actions CI/CD (build, test, push image, deploy bằng script) |
| Test | xUnit + Testcontainers (PostGIS thật) cho backend; Vitest + Testing Library cho web; **Playwright E2E** cho 14 kịch bản trình diễn; flutter_test cho mobile |

Môi trường dev của tôi là **Windows (CMD/PowerShell) + Docker Desktop**. Mọi script phải chạy được trên Windows (cung cấp `.ps1` hoặc `.cmd` song song với `.sh`).

---

## 2. Cấu trúc repo

```
BlueAddress/
├─ SPEC.md                    # file này
├─ CLAUDE.md                  # quy ước code, lệnh build/test (bạn tự tạo và cập nhật)
├─ docker-compose.yml         # postgis, minio, api, web, portal, osrm, nginx
├─ docker-compose.dev.yml
├─ .env.example
├─ backend/
│  ├─ src/BlueAddress.Domain/
│  ├─ src/BlueAddress.Application/
│  ├─ src/BlueAddress.Infrastructure/
│  ├─ src/BlueAddress.Api/
│  └─ tests/ (Unit, Integration)
├─ web/                       # React quản trị & nghiệp vụ
├─ portal/                    # React cổng tra cứu công khai
├─ mobile/                    # Flutter (android + web PWA)
├─ e2e/                       # Playwright — 14 kịch bản trình diễn
├─ tools/
│  ├─ osm-streets-import/     # script lấy tuyến đường từ OSM cho 1 vùng
│  ├─ seed/                   # sinh dữ liệu demo
│  └─ backup/                 # pg_dump + mc mirror
└─ docs/                      # HDSD từng vai trò, tài liệu quản trị, API, triển khai, cấu trúc CSDL
```

---

## 3. Quy ước chung (áp dụng cho mọi phân hệ)

1. **Giao diện 100% tiếng Việt**, Unicode TCVN 6909:2001 (UTF-8 NFC), định dạng ngày `dd/MM/yyyy`, số `1.234,5`. Có **chế độ sáng/tối**, responsive đến màn hình 360px.
2. **Danh sách**: phân trang phía máy chủ, sắp xếp, lọc, tìm kiếm, chọn cột, xuất Excel theo đúng bộ lọc đang áp dụng.
3. **Khóa chính** là `Guid` (UUIDv7). Bản ghi mới tạo từ mobile dùng UUID sinh tại client để đồng bộ offline không trùng.
4. **Soft delete** (`IsDeleted`, `DeletedAt`, `DeletedBy`) cho mọi dữ liệu nghiệp vụ. Xóa cứng chỉ dành cho quản trị, có ghi nhật ký.
5. **Optimistic concurrency** dùng cột `xmin` của PostgreSQL. Xung đột trả HTTP 409 kèm dữ liệu hiện tại.
6. **Nhật ký tự động (QT-07)**: EF Core `SaveChangesInterceptor` ghi `AuditLog` cho mọi Thêm/Sửa/Xóa/Phê duyệt: người dùng, thời điểm, IP, User-Agent, loại thực thể, Id, hành động, JSON giá trị **trước và sau** (chỉ các trường thay đổi). Che (mask) CCCD và số điện thoại trong nhật ký.
7. **Phạm vi dữ liệu (QT-06)**: áp dụng bằng EF Core Global Query Filter theo `AdminUnitId` của người dùng, cộng các nhiệm vụ được giao. **Từ chối mặc định (deny by default)** khi không xác định được phạm vi.
8. **API chuẩn REST** `/api/v1/...`, OpenAPI/Swagger đầy đủ mô tả tiếng Việt và ví dụ, ProblemDetails cho lỗi, mã lỗi nghiệp vụ dạng `HS_NUMBER_LOCKED`. Web và mobile **dùng chung một API**.
9. **Danh mục cấu hình được, không sửa code**: vai trò, quyền gán cho vai trò, trạng thái hồ sơ (kèm màu), loại công trình, hiện trạng sử dụng, mẫu in, quy tắc đánh số.
10. Mọi thời gian lưu **UTC**, hiển thị giờ Việt Nam (UTC+7).

---

## 4. Mô hình dữ liệu (CSDL có dữ liệu không gian)

Tạo migration EF Core cho các bảng dưới đây. Tên bảng snake_case, có index GIST cho mọi cột hình học.

### 4.1. Đơn vị hành chính, tổ chức, người dùng
- `admin_units`: Id, Code, Name, Level (`Province` | `Commune` (Xã/Phường) | `Hamlet` (Ấp/Thôn/Khu phố)), ParentId, Boundary `MultiPolygon` (tùy chọn), Population, HouseholdCount, SortOrder.
- `departments` (QT-04): Id, Name, AdminUnitId, ParentId.
- `users`: Id, Username, PasswordHash, FullName, Email, Phone, DepartmentId, **AccountLevel** (`System` | `Commune` | `Hamlet`), AdminUnitId, IsLocked, LockReason, FailedLoginCount, LockoutEnd, MustChangePassword, LastLoginAt, AvatarUrl.
- `roles`, `permissions`, `role_permissions`, `user_roles`. Xem danh sách quyền ở Mục 5.3.
- `refresh_tokens`: Id, UserId, **TokenHash** (SHA-256), FamilyId, ExpiresAt, CreatedAt, CreatedByIp, RevokedAt, RevokedReason, ReplacedByTokenId, DeviceInfo.

### 4.2. Danh mục
- `streets` (DM-02, DM-03): Id, Code, Name, **Type** (`Đường`, `Phố`, `Hẻm`, `Ngõ`, `Ngách`, `Kiệt`), ParentStreetId (hẻm thuộc đường nào), AdminUnitId (xã) + danh sách khu phố đi qua (bảng `street_hamlets`), StartPointName, EndPointName, **Geometry `LineString`** (vẽ theo hướng đánh số: điểm đầu → điểm cuối), **LengthM** (tính tự động bằng `ST_Length(geography)`), **NumberingDirection** (mô tả và cờ đảo chiều), OddSide (`Left` | `Right`, mặc định Left = lẻ, cấu hình được theo TT 08/2024), WidthM, Aliases (các tên gọi khác, dùng cho đối soát tên đường), Status.
- `street_signs` (biển tên đường): Id, StreetId, Location `Point`, Status (`Đã gắn`, `Chưa gắn`, `Hư hỏng`), PhotoIds, InstalledAt.
- `building_types`, `usage_statuses` (DM-04): Id, Code, Name, SortOrder, IsActive.
- `record_statuses` (DM-05): Id, Code, Name, **ColorHex**, Group (`HouseNumber` | `Survey` | `Plate` | `Dossier`), IsFinal, SortOrder.
- `system_settings` (QT-08, QT-09): Key/Value JSON. Gồm: tên đơn vị, logo, khóa bản đồ nền Web, khóa bản đồ nền Mobile, nhà cung cấp chỉ đường, bật/tắt lớp POI, quy tắc đánh số (OddSide mặc định, kiểu số phụ `Letter` 15A/15B hoặc `Slash` 15/1), thời hạn khóa sửa số nhà (mặc định 48 giờ), bán kính tra cứu lân cận (mặc định 500 m), ngưỡng độ chính xác GPS (mặc định 15 m), loại ảnh bắt buộc.

### 4.3. Hồ sơ số nhà (thực thể trung tâm)
`houses`:
- **Định danh**: Id, **HouseCode** (mã định danh duy nhất, dạng `{MãXã}-{000001}`, không đổi suốt vòng đời), **QrToken** (chuỗi ngẫu nhiên 16 ký tự, dùng cho URL công khai, không suy ra được Id).
- **Địa bàn**: CommuneId, HamletId, StreetId, ParentStreetId (nếu nằm trong hẻm).
- **Số nhà**: CurrentNumber (chuỗi hiển thị, ví dụ `15A`), MainNumber (int), SubSuffix (`A`/`B`… hoặc `/1`), **NumberType** (`Chính` | `Phụ`), **PositionType** (`Mặt đường` | `Trong hẻm`), **Side** (`Lẻ` | `Chẵn`), **NumberStatus** (`Đã có số` | `Chưa có số` | `Dự kiến cấp mới` | `Dự kiến cấp đổi`).
- **Địa chỉ**: OldAddress (địa chỉ trước sắp xếp đơn vị hành chính hoặc trước cấp đổi), NewAddress (địa chỉ chuẩn hóa hiện hành, tự sinh: `{Số nhà} {Tên đường}, {Khu phố}, {Phường}, {Tỉnh}`), StandardizedAddressJson (cấu trúc tách trường).
- **Chủ hộ / người đại diện**: OwnerName, OwnerIdNumber (CCCD, **mã hóa AES-256** ở mức ứng dụng, lưu thêm hash để tìm kiếm chính xác), OwnerPhone (mã hóa + hash), RepresentativeName, HouseholdCount (số hộ trong nhà).
- **Công trình**: BuildingTypeId, Floors, LandAreaM2, FloorAreaM2, UsageStatusId, NeedsPlate (bool), Notes.
- **Không gian (HS-05)**: Location `Point`, LocationAccuracyM, LocationSource (`GPS` | `Bản đồ` | `Nhập liệu`), **ChainageM** (khoảng cách từ điểm đầu tuyến, tính bằng `ST_LineLocatePoint` × chiều dài tuyến, cập nhật khi đổi vị trí hoặc đổi tuyến), **ComputedSide** (bên trái/phải so với hướng tuyến, tính bằng tích có hướng).
- **Quy trình**: **ReviewStage** (HS-07: `Đề xuất` | `Đã kiểm tra` | `Đã duyệt` | `Đã ký duyệt` | `Từ chối`), StatusId (FK `record_statuses`), **NeedsResurvey** + ResurveyReason + ResurveyMarkedBy/At (HS-10).
- **Nguồn gốc (DM-06)**: Source (`Nhập ban đầu` | `Tạo mới` | `Khảo sát`), ImportBatchId.
- **Khóa số (HS-03)**: NumberEditableUntil = CreatedAt + 48 giờ.
- Audit chuẩn: CreatedAt/By, UpdatedAt/By, xmin.

Các bảng con:
- `house_address_history`: HouseId, OldNumber, NewNumber, OldAddress, NewAddress, ChangeType (`Cấp mới`, `Cấp đổi`, `Cấp lại`, `Điều chỉnh`, `Sắp xếp ĐVHC`), Reason, DecisionNo, EffectiveDate, ChangedBy, ChangedAt.
- `house_change_log` (HS-06): bảng diff chi tiết từng trường (Field, OldValue, NewValue, ChangedBy, ChangedAt). Có thể dùng chung `audit_logs` nhưng phải có API riêng xem theo hồ sơ.
- `house_photos` (HS-04): Id, HouseId, **PhotoType** (`Mặt tiền` | `Biển số` | `Hiện trạng`), ObjectKey (MinIO), ThumbnailKey, TakenAt, Location `Point` (từ EXIF hoặc GPS của thiết bị), UploadedBy.
- `house_review_events`: chuyển giai đoạn duyệt (từ, đến, người, thời điểm, lý do). Đây là lịch sử xử lý dùng trong trình diễn.

### 4.4. Phương án đánh số (PA)
- `numbering_plans`: Id, Code, Name, StreetId, **Scope** (FromChainageM, ToChainageM hoặc toàn tuyến), **SplitOddEven** (bool), **OddSide**, StartNumber, Step (mặc định 2 nếu tách chẵn/lẻ, 1 nếu không), **Method** (`Tuần tự` theo thứ tự nhà | `Theo khoảng cách` mét từ điểm đầu tuyến), Status (`Nháp` | `Chờ duyệt` | `Đã duyệt` | `Bị từ chối`), SubmittedBy/At, ApprovedBy/At, RejectReason.
- `numbering_plan_items`: PlanId, HouseId, Side, OrderIndex, OldNumber, **ProposedNumber**, ValidationErrors (JSON), IsManualOverride.

### 4.5. Biển số nhà (BS)
- `house_plates`: Id, HouseId, PlateNumber (số trên biển), **IssueType** (`Cấp mới` | `Cấp đổi` | `Cấp lại`), **Status** (`Đã cấp` | `Đã gắn` | `Chưa gắn được` | `Đã thu hồi`), IssuedAt, InstalledAt, InstalledBy, NotInstalledReason, RevokedAt, RevokeReason, PhotoIds, Location `Point`, InstallTaskId.
- `house_plate_events`: lịch sử vòng đời từng biển (BS-04).

### 4.6. Khảo sát (KS) và thi công gắn biển (TC)
- `campaigns`: Id, **Type** (`Khảo sát` | `Thi công`), Name, StartDate, EndDate, CommuneId, Status, PlannedHouseCount.
- `zones`: Id, CampaignId, Name, Geometry `Polygon` (vẽ trên bản đồ), Color.
- `zone_streets`: ZoneId, StreetId.
- `field_tasks`: Id, CampaignId, ZoneId, AssigneeUserId, **QuotaHouses** (chỉ tiêu số nhà), DueDate, Notes, **Status** (`Được giao` | `Đang thực hiện` | `Đã gửi` | `Hoàn thành` | `Cần làm lại`), StartedAt, SubmittedAt, CompletedAt.
- `field_task_events` (dòng thời gian): TaskId, EventType, Message, ByUserId, At.
- `field_task_houses`: TaskId, HouseId, Result (`Chờ nghiệm thu` | `Đạt` | `Khảo sát lại`), ReviewNote.
- `daily_plans`: CampaignId, Date, UserId (tùy chọn), HamletId (tùy chọn), PlannedCount. Dùng để so sánh kế hoạch với thực hiện.

### 4.7. Hồ sơ hành chính (HC)
- `admin_dossiers`: Id, **DossierNo** (`HS-YYYY-nnnnnn`, sinh tự động theo năm bằng sequence riêng từng năm, không trùng khi chạy đồng thời), **RequestType** (`Cấp số nhà mới` | `Điều chỉnh số nhà` | `Cấp lại` | `Xác nhận số nhà`), Channel (`Trực tiếp` | `Cổng tra cứu` | `Dịch vụ công`), ApplicantName, ApplicantIdNumber (mã hóa), ApplicantPhone (mã hóa), ApplicantAddress, Content, HouseId (liên kết, HC-03), **CurrentStep**, Status, ReceivedAt, DueDate (theo thời hạn giải quyết cấu hình), CompletedAt, Result, RejectReason, TrackingCode (mã tra cứu cho người dân), SignedPdfKey.
- `dossier_steps`: DossierId, **Step** (8 bước, HC-02: `Tiếp nhận` → `Phân công` → `Thẩm định` → `Khảo sát` → `Duyệt/Cấp số` → `Cấp biển` → `Trả kết quả`, nhánh `Từ chối`), AssigneeUserId, StartedAt, **DueAt**, CompletedAt, Note, IsOverdue.
- `dossier_attachments`: DossierId, StepId, FileName, ObjectKey, DocType (đơn đề nghị, giấy tờ đất, CCCD, ảnh, khác), UploadedBy.
- `dossier_notes`: ghi chú nội bộ.
- `citizen_feedback` (phản ánh sai sót từ cổng công khai): Id, HouseId (tùy chọn), QrToken, Type (`Sai số nhà` | `Sai vị trí` | `Sai tên đường` | `Biển hư hỏng` | `Khác`), Content, ContactPhone (mã hóa, tùy chọn), PhotoKey, Status, HandledBy, Response, TrackingCode.

### 4.8. Hệ thống
- `audit_logs` (QT-07), `notifications` (TB-01: UserId, Title, Body, Link, IsRead, CreatedAt, Type), `reminders` (TB-02), `import_batches` (DM-06: file, người nhập, số dòng, số lỗi, file lỗi), `backup_jobs` (thời điểm, kích thước, trạng thái, đường dẫn, lần thử phục hồi gần nhất), `client_telemetry` (QT-10: lỗi JS, thời gian tải bản đồ), `api_clients` (khóa API cho LGSP: ClientId, SecretHash, Scopes, IsActive).

---

## 5. Phân hệ Quản trị hệ thống (QT)

### QT-01 Đăng nhập, xác thực [BB]
- Đăng nhập bằng username và mật khẩu. Mật khẩu băm bằng **PBKDF2 của ASP.NET Identity `PasswordHasher`** (hoặc Argon2id).
- Phiên làm việc: **access token JWT 15 phút** + **refresh token 7 ngày**. Refresh token:
  - Sinh ngẫu nhiên 64 byte, **chỉ lưu hash SHA-256** trong DB.
  - **Dùng một lần (rotation)**: mỗi lần refresh cấp token mới, token cũ bị đánh dấu `ReplacedBy`.
  - **Phát hiện tái sử dụng**: nếu một token đã bị thay thế mà được dùng lại thì **thu hồi toàn bộ FamilyId** (đăng xuất mọi thiết bị của chuỗi đó) và ghi nhật ký cảnh báo an ninh.
- Web lưu refresh token trong cookie `HttpOnly; Secure; SameSite=Strict`. Mobile lưu trong `flutter_secure_storage`.
- **Giới hạn đăng nhập sai**: sai 5 lần thì khóa 15 phút (cấu hình được). Kèm rate limit theo IP. Thông báo lỗi không tiết lộ username có tồn tại hay không.
- **Đăng xuất**: thu hồi refresh token trên máy chủ. Có nút "Đăng xuất khỏi tất cả thiết bị".
- Chính sách mật khẩu: tối thiểu 8 ký tự, có chữ hoa, chữ thường, số. Bắt buộc đổi mật khẩu lần đầu. Không trùng 3 mật khẩu gần nhất.

### QT-02 Tài khoản cá nhân [BB]
Xem, sửa họ tên, email, điện thoại, ảnh đại diện; đổi mật khẩu (nhập mật khẩu cũ); xem vai trò, phạm vi dữ liệu và danh sách phiên đang đăng nhập.

### QT-03 Quản lý người dùng [BB]
Thêm, sửa, **khóa/mở khóa**, đặt lại mật khẩu. Phân cấp tài khoản **Hệ thống / Xã-Phường / Ấp-Thôn-Khu phố**, gán đơn vị hành chính, phòng ban, vai trò. Lọc theo cấp, đơn vị, phòng ban, vai trò, trạng thái. Nhập danh sách người dùng từ Excel.

### QT-04 Quản lý phòng ban [BB]
CRUD danh mục phòng ban cấp xã và cấp ấp (dạng cây), dùng để gán và lọc người dùng.

### QT-05 Vai trò và phân quyền [BB]
- Tạo, sửa, xóa vai trò động.
- Màn hình **ma trận quyền**: hàng là quyền, nhóm theo phân hệ; cột là vai trò; tích chọn để gán. Có nút **"Xuất ma trận phân quyền ra Excel/PDF"** để đưa vào hồ sơ dự thầu.
- **Vai trò mặc định** (seed, không xóa được): `Quản trị viên`, `Lãnh đạo` (phê duyệt, ký duyệt), `Cán bộ địa chính` (cán bộ phường / nghiệp vụ), `Cán bộ kiểm tra`, `Cán bộ khảo sát`, `Cán bộ thi công`.

#### Danh sách quyền (tối thiểu 32, thực tế seed 45 quyền)
| Nhóm | Mã quyền |
|---|---|
| Hệ thống | `system.users.view`, `system.users.manage`, `system.roles.manage`, `system.departments.manage`, `system.settings.manage`, `system.audit.view`, `system.backup.manage`, `system.monitor.view`, `system.api_clients.manage` |
| Danh mục | `catalog.adminunits.manage`, `catalog.streets.view`, `catalog.streets.manage`, `catalog.streets.edit_geometry`, `catalog.lists.manage`, `catalog.import` |
| Hồ sơ số nhà | `house.view`, `house.create`, `house.update`, `house.delete`, `house.edit_number_after_lock` (quyền đặc biệt HS-03), `house.view_pii` (xem CCCD/SĐT đầy đủ), `house.photo.add`, `house.photo.delete`, `house.location.edit`, `house.export`, `house.qr.print`, `house.mark_resurvey`, `house.review.check` (chuyển sang Đã kiểm tra), `house.review.approve` (Đã duyệt), `house.review.sign` (Đã ký duyệt), `house.review.reject` |
| Phương án | `plan.view`, `plan.manage`, `plan.submit`, `plan.approve` |
| Biển số | `plate.view`, `plate.issue`, `plate.confirm_install`, `plate.revoke` |
| Khảo sát / thi công | `survey.campaign.manage`, `survey.task.assign`, `survey.task.execute`, `survey.accept`, `install.campaign.manage`, `install.task.execute`, `install.accept` |
| Hồ sơ hành chính | `dossier.receive`, `dossier.assign`, `dossier.process`, `dossier.approve`, `dossier.sign`, `dossier.reopen` |
| Báo cáo | `report.view`, `report.export`, `dashboard.view` |
| Phản ánh | `feedback.handle` |

Phân quyền kiểm tra **ở API** bằng policy-based authorization (`[HasPermission("house.review.approve")]`). UI chỉ ẩn/hiện theo quyền, không phải lớp bảo vệ chính.

### QT-06 Phân quyền phạm vi dữ liệu [BB]
- Tài khoản cấp **Ấp/Khu phố** chỉ đọc, ghi dữ liệu thuộc khu phố được giao **và** các nhiệm vụ (`field_tasks`) giao cho chính mình, kể cả khi nhiệm vụ nằm ngoài khu phố.
- Cấp **Xã/Phường**: toàn bộ dữ liệu của xã. Cấp **Hệ thống**: toàn bộ.
- Không xác định được phạm vi (ví dụ user chưa gán đơn vị) thì trả về **rỗng hoặc HTTP 403** (deny by default).
- Viết **integration test** chứng minh: user khu phố A gọi API lấy hồ sơ khu phố B thì nhận 404/403.

### QT-07 Nhật ký hệ thống [BB]
Màn hình tra cứu nhật ký: lọc theo người dùng, thời gian, loại đối tượng, hành động, từ khóa. Xem chi tiết **giá trị trước và sau** dạng bảng so sánh (diff, tô màu). Xuất Excel. Từ một hồ sơ nhà bấm "Xem nhật ký" để lọc sẵn theo hồ sơ đó (phục vụ tình huống trình diễn 13).

### QT-08 Cấu hình hệ thống, nhận diện [BB]
Cấu hình tham số dùng chung (Mục 4.2 `system_settings`). Tải lên logo và tên đơn vị, hiển thị đồng bộ trên Web, Mobile (mobile lấy qua `/api/v1/config/public` khi khởi động và cache offline) và cổng tra cứu.

### QT-09 Cấu hình bản đồ [BB]
Khai báo **khóa dịch vụ bản đồ nền riêng cho Web và Mobile**. Chọn nhà cung cấp nền giao thông và nền vệ tinh, khai báo nền dự phòng. **Bật/tắt lớp điểm quan tâm (POI)**. Thay đổi có hiệu lực ngay không cần build lại.

### QT-10 Giám sát hệ thống [KK, vẫn làm]
- Trang "Tình trạng hệ thống": trạng thái API, PostgreSQL, PostGIS (`SELECT postgis_full_version()`), MinIO, OSRM, Hangfire (dùng ASP.NET HealthChecks), dung lượng đĩa, kích thước DB, lần sao lưu gần nhất.
- Thu thập **lỗi JS và thời gian tải bản đồ phía người dùng** (web gửi về `/api/v1/telemetry`), hiển thị biểu đồ.

---

## 6. Phân hệ Danh mục dùng chung (DM)

### DM-01 Đơn vị hành chính [BB]
CRUD Xã/Phường, Ấp/Thôn/Khu phố dạng cây. Vẽ hoặc nhập ranh giới khu phố (GeoJSON) để làm **bản đồ chuyên đề**.

### DM-02 Đường/phố, hẻm/ngõ [BB]
CRUD tuyến đường theo đơn vị hành chính: tên, loại, đường cha (với hẻm), điểm đầu, điểm cuối, **chiều dài (tự tính)**, **hướng đánh số**, bên số lẻ, các khu phố đi qua, tên gọi khác. Danh sách tuyến có cột "Số nhà đã khảo sát / đã đánh số".

### DM-03 Số hóa tuyến đường trên bản đồ [BB]
- **Vẽ, chỉnh sửa đỉnh, xóa** hình học tuyến trên bản đồ; nút **"Đảo chiều tuyến"** (đổi hướng đánh số); hiển thị mũi tên chỉ hướng và nhãn "Điểm đầu"/"Điểm cuối".
- **Đối soát tên đường**: màn hình liệt kê các giá trị tên đường trong hồ sơ nhà (đặc biệt từ dữ liệu nhập) **chưa khớp danh mục**. Hệ thống **gợi ý tên chuẩn** bằng so khớp mờ: bỏ dấu, chuẩn hóa tiền tố `Đ.`, `Đường`, `HXH`, `Hẻm`; dùng trigram `pg_trgm` + Levenshtein. Cán bộ chọn tên đúng rồi áp dụng hàng loạt.
- Công cụ `tools/osm-streets-import`: lấy tuyến đường từ OpenStreetMap (file `.osm.pbf` hoặc Overpass) cho một bbox và nạp vào danh mục. Dùng để **cấu hình sẵn dữ liệu nền trong 7 ngày đầu** (tiêu chí chấm điểm Nhóm 8).

### DM-04 Loại công trình, hiện trạng sử dụng [BB]
CRUD danh mục; seed sẵn giá trị: nhà ở riêng lẻ, nhà chung cư, nhà xưởng, trụ sở cơ quan, trường học, cơ sở tôn giáo, chợ, cửa hàng, đất trống…; hiện trạng: đang ở, cho thuê, kinh doanh, bỏ trống, đang xây dựng.

### DM-05 Trạng thái hồ sơ [BB]
CRUD trạng thái kèm **màu hiển thị**. Màu dùng **thống nhất** trên bảng (tag), trên điểm đánh dấu bản đồ (web và mobile) và trên chú giải bản đồ.

### DM-06 Nhập dữ liệu từ Excel/CSV [BB] — RẤT QUAN TRỌNG CHO TRÌNH DIỄN
Wizard 4 bước:
1. Tải file `.xlsx`/`.csv` (UTF-8 hoặc Windows-1258, tự nhận diện), chọn sheet và dòng tiêu đề.
2. **Ánh xạ cột** file ↔ trường hệ thống. Tự đoán theo tên cột tiếng Việt có dấu/không dấu. Có thể lưu mẫu ánh xạ.
3. **Kiểm tra trước khi nhập**: bắt buộc nhập, định dạng (CCCD 12 số, SĐT), tọa độ hợp lệ (nằm trong ranh giới xã), tên đường chưa khớp danh mục (chuyển sang màn đối soát DM-03), **trùng lặp** (trùng số nhà trên cùng tuyến, trùng CCCD chủ hộ). Hiển thị số dòng hợp lệ/lỗi, **tải file lỗi** có cột ghi lý do.
4. Nhập. Mọi hồ sơ được gắn `Source = Nhập ban đầu` và `ImportBatchId`; có thể **hoàn tác cả lô**.

Hỗ trợ nhập cả **danh mục ấp/thôn, tuyến đường** và **GeoJSON** (điểm nhà, tuyến đường, ranh giới).

---

## 7. Phân hệ Quản lý hồ sơ số nhà (HS)

### HS-01 Danh sách, tìm kiếm, lọc [BB]
- **Thanh chỉ số tổng hợp** ở đầu trang (bấm vào là lọc theo): tổng số nhà, đã có số, chưa có số, dự kiến cấp mới, dự kiến cấp đổi, chờ kiểm tra, chờ duyệt, cần khảo sát lại, chưa gắn biển.
- **Tìm kiếm** theo số nhà, tên đường, chủ hộ (không dấu), SĐT, CCCD (tìm chính xác qua hash), mã định danh.
- **Lọc đa điều kiện**: khu phố, tuyến đường, trạng thái số nhà, loại số (chính/phụ), vị trí (mặt đường/trong hẻm), giai đoạn duyệt, nguồn gốc, tình trạng biển, cần khảo sát lại, khoảng ngày tạo, người tạo.
- Chế độ xem **Bảng** và **Bản đồ** dùng chung bộ lọc (BD-04).

### HS-02 Lập, cập nhật, xóa hồ sơ [BB]
- Form theo nhóm: Địa bàn và địa chỉ; Số nhà; Chủ hộ/người đại diện; Công trình; Vị trí (bản đồ mini, chọn điểm hoặc lấy GPS); Ảnh; Ghi chú.
- Trường: địa chỉ cũ, địa chỉ mới (tự sinh, cho phép sửa), chủ hộ, CCCD, SĐT, loại công trình, số tầng, diện tích, hiện trạng, **phía đường (chẵn/lẻ)** (tự gợi ý từ vị trí so với tuyến), nhu cầu gắn biển, ghi chú.
- **Kiểm tra ràng buộc khi nhập** (Nhóm 4 chấm điểm): bắt buộc nhập, định dạng, **cảnh báo trùng số trên cùng tuyến ngay khi gõ**, cảnh báo phía chẵn/lẻ không khớp số, cảnh báo vị trí cách tuyến đường > 100 m, cảnh báo thiếu ảnh bắt buộc.
- **Xóa nhiều hồ sơ** (chọn nhiều dòng), có xác nhận và lý do.
- Khi đổi số nhà hoặc địa chỉ: **tự ghi `house_address_history`**, lưu đồng thời địa chỉ cũ và địa chỉ mới (tình huống trình diễn 2).

### HS-03 Kiểm soát chỉnh sửa số nhà [BB]
Trường số nhà **chỉ sửa được trong 48 giờ** kể từ khi tạo (cấu hình được). Quá hạn thì ô bị khóa, có biểu tượng ổ khóa và tooltip "Hết thời hạn chỉnh sửa". Chỉ người có quyền `house.edit_number_after_lock` mới sửa được, và **bắt buộc nhập lý do**. Kiểm tra cả ở API.

### HS-04 Ảnh hiện trạng [BB]
Tải lên nhiều ảnh, chọn **loại ảnh** (Mặt tiền / Biển số / Hiện trạng). Nén về tối đa 1920px và tạo thumbnail. Đọc tọa độ GPS từ EXIF. Xem ảnh dạng gallery có phóng to. Thêm ảnh và xóa ảnh là **hai quyền riêng**.

### HS-05 Tọa độ vị trí [BB]
Lưu tọa độ GPS (kèm độ chính xác). **Kéo thả điểm trên bản đồ** để hiệu chỉnh, ghi lịch sử vị trí cũ/mới. Tự tính lại `ChainageM` và `ComputedSide`.

### HS-06 Lịch sử thay đổi [BB]
Tab "Lịch sử" trong hồ sơ: dòng thời gian mọi thay đổi (người, thời điểm, trường, **giá trị trước → sau**), lịch sử địa chỉ, lịch sử duyệt, lịch sử biển số.

### HS-07 Giai đoạn duyệt [BB]
5 giai đoạn: **Đề xuất → Đã kiểm tra → Đã duyệt → Đã ký duyệt**, nhánh **Từ chối**. Mỗi bước chuyển kiểm tra quyền tương ứng (`house.review.check` / `approve` / `sign` / `reject`), bắt buộc lý do khi từ chối hoặc trả lại, gửi **thông báo** cho người lập hồ sơ. Hỗ trợ **duyệt hàng loạt** theo danh sách đã lọc.

Đây là quy trình "khảo sát → kiểm tra → yêu cầu hiệu chỉnh → phê duyệt" trong tiêu chí bắt buộc 7:
- "Trả lại để hiệu chỉnh" = chuyển về `Đề xuất` + đánh dấu `NeedsResurvey` + lý do + thông báo (tình huống 5).
- Chỉ vai trò có `house.review.approve` mới thấy nút Phê duyệt. Gọi API trái quyền nhận 403 (tình huống 6).

### HS-08 Mã QR, in tem [BB]
- Mỗi hồ sơ có **mã QR** trỏ tới `https://{portal}/q/{QrToken}`.
- **In tem QR**: chọn nhiều hồ sơ, xuất PDF khổ tem (cấu hình kích thước, mặc định 50×30 mm, nhiều tem/trang A4). Tem gồm logo, số nhà, tên đường, QR, mã định danh.
- **Mẫu biển số nhà có QR** (PDF thiết kế biển, tham chiếu kích thước biển theo TT 08/2024) để gửi đơn vị sản xuất biển.

### HS-09 Xuất Excel [BB]
Xuất danh sách theo **đúng bộ lọc đang áp dụng**; chọn cột; tối đa 100.000 dòng (chạy nền nếu lớn, xong thì báo qua thông báo). CCCD/SĐT bị che nếu người xuất không có `house.view_pii`.

### HS-10 Đánh dấu khảo sát lại [BB]
Người duyệt đánh dấu **từng nhà cần khảo sát lại kèm lý do** (từ danh sách hoặc từ bản đồ). Nhà được đưa vào danh sách "Cần khảo sát lại" của cán bộ khảo sát phụ trách. **Cán bộ khảo sát chỉ được sửa những nhà đang bị đánh dấu** (kiểm tra ở API). Gửi lại xong thì gỡ cờ và chờ nghiệm thu.

---

## 8. Phân hệ Bản đồ số (BD)

### BD-01 Bản đồ nền [BB]
- Chuyển nền **Giao thông** (mặc định OSM raster, hoặc VietMap/Google nếu có khóa) ↔ **Vệ tinh** (mặc định Esri World Imagery).
- **Bản đồ dự phòng**: theo dõi lỗi tải tile. Nếu > 30% tile lỗi trong 10 giây thì **tự chuyển sang nền dự phòng** và hiện thông báo. Có nút chọn thủ công.
- Lớp POI bật/tắt theo cấu hình QT-09.

### BD-02 Hiển thị hồ sơ trên bản đồ [BB]
- Điểm đánh dấu **tô màu theo trạng thái** (DM-05), có chú giải.
- **Tự gom cụm** các điểm gần nhau, hiện số lượng, bấm để phóng to.
- **Hiệu năng**: chỉ tải dữ liệu trong **vùng đang hiển thị** (`GET /api/v1/map/houses?bbox=...&zoom=...&filters...`, dùng `ST_MakeEnvelope` + index GIST). Ở zoom thấp, server trả **cụm đã tính sẵn** bằng `ST_SnapToGrid`/`ST_ClusterKMeans`. Phải chạy mượt với 50.000 điểm.
- Bấm vào điểm: popup tóm tắt (số nhà, địa chỉ, trạng thái, ảnh thumbnail), các nút "Xem hồ sơ", "Chỉ đường", "Nhà lân cận".
- Lớp tuyến đường (màu theo loại, nhãn tên), ranh giới khu phố, biển tên đường.

### BD-03 Tra cứu lân cận [BB]
Bấm một điểm bất kỳ trên bản đồ để liệt kê **các nhà trong bán kính 500 m**, sắp xếp theo khoảng cách, hiện khoảng cách (m). Vẽ vòng tròn bán kính. Dùng `ST_DWithin(geography)` + `ST_Distance`.

### BD-04 Định vị, danh sách đồng bộ [BB]
Nút **"Vị trí của tôi"** (Geolocation API). **Bảng danh sách bên cạnh bản đồ đồng bộ hai chiều** với bộ lọc và điểm đánh dấu: bấm dòng thì bản đồ bay tới điểm; di chuyển hoặc phóng bản đồ thì danh sách cập nhật theo vùng nhìn thấy (tùy chọn "Chỉ hiển thị trong vùng bản đồ").

### BD-05 Hiển thị phân vùng, tuyến [BB]
Hiển thị **phân vùng và tuyến của đợt khảo sát/thi công đã giao**, tô màu theo cán bộ phụ trách hoặc tiến độ.

### Tìm kiếm và chỉ đường (tiêu chí 17, chấm điểm III.4, tình huống 8)
- Ô tìm kiếm trên bản đồ: gõ số nhà + tên đường (hoặc mã định danh, tên chủ hộ) thì gợi ý, chọn để bay tới.
- **Chỉ đường**: chọn điểm xuất phát (vị trí hiện tại, hoặc bấm trên bản đồ, hoặc trụ sở UBND phường) → điểm đến là nhà đang chọn. Gọi `IRoutingProvider` (OSRM). Vẽ tuyến đường đi, hiện quãng đường, thời gian và chỉ dẫn từng bước bằng tiếng Việt. Có nút phụ "Mở trong Google Maps".

### Bản đồ chuyên đề (tiêu chí 16)
Tô màu ranh giới khu phố theo tỷ lệ % đã đánh số / đã khảo sát / đã gắn biển (choropleth, chú giải theo nấc).

---

## 9. Phân hệ Phương án đánh số (PA) — có thuật toán

### PA-01 Lập phương án [BB]
Mỗi phương án gắn **một tuyến đường**. Khai báo: phạm vi (toàn tuyến hoặc đoạn theo mét), **tách chẵn/lẻ hai bên**, bên số lẻ, số bắt đầu, bước nhảy, phương pháp (Tuần tự | Theo khoảng cách).

### PA-02 Chọn nhà, sinh số tự động [BB]
- Thêm nhà vào phương án: chọn trên bản đồ (khoanh vùng) hoặc "Lấy tất cả nhà thuộc tuyến trong phạm vi". Chọn hoặc xác nhận **bên đường** (mặc định lấy `ComputedSide`).
- **Thuật toán sinh số đề xuất**:
  - Sắp xếp nhà mỗi bên theo `ChainageM` tăng dần.
  - **Tuần tự**: bên lẻ 1, 3, 5…; bên chẵn 2, 4, 6… (theo số bắt đầu và bước nhảy).
  - **Theo khoảng cách**: số = làm tròn(ChainageM / khoảng cách quy ước), rồi điều chỉnh cho đúng chẵn/lẻ và không trùng.
- Bảng **đối chiếu Số cũ | Số đề xuất | Chênh lệch**, cho sửa tay từng dòng (đánh dấu `IsManualOverride`). Xem trước trên bản đồ: nhãn số đề xuất hiện cạnh từng điểm.

### PA-03 Kiểm tra hợp lệ [BB]
Trước khi trình duyệt, tự kiểm tra và liệt kê lỗi:
- trùng số (trong phương án và với nhà ngoài phương án cùng tuyến);
- thiếu thông tin bên đường;
- sai chẵn/lẻ so với bên đường;
- **sai thứ tự** (số không tăng dần theo `ChainageM` trên cùng một bên);
- nhà nằm ngoài phạm vi;
- nhà chưa có tọa độ.

Còn lỗi mức "Nghiêm trọng" thì không cho trình duyệt.

### PA-04 Trình duyệt, phê duyệt [BB]
`Nháp → Chờ duyệt → Đã duyệt | Bị từ chối`. Từ chối **bắt buộc ghi lý do**. **Khi phê duyệt** (một transaction):
- số đề xuất tự trở thành **số chính thức** trong hồ sơ;
- ghi `house_address_history` (ChangeType = Cấp mới / Cấp đổi);
- cập nhật NumberStatus = `Đã có số`;
- tạo bản ghi biển số `Đã cấp` cho nhà có nhu cầu gắn biển;
- dashboard cập nhật ngay (tình huống 11).

### Gợi ý số nhà cho nhà mới, nhà xây xen giữa (chấm điểm III.13, tình huống 14) — BẮT BUỘC LÀM KỸ
API `POST /api/v1/houses/{id}/suggest-number` (và nút "Gợi ý số" trên form web và mobile):
1. Xác định tuyến, bên đường (`ComputedSide`), `ChainageM` của nhà mới.
2. Tìm nhà liền trước (P) và liền sau (N) **cùng bên**, đã có số, theo `ChainageM`.
3. Nếu giữa số của P và N còn **số trống đúng chẵn/lẻ** (ví dụ P = 11, N = 15 thì còn 13), gợi ý số đó.
4. Nếu không còn (P = 13, N = 15) thì gợi ý **số phụ** từ số chính của P theo kiểu cấu hình (`13A`, rồi `13B` nếu `13A` đã có; hoặc `13/1`).
5. Nhà nằm sau nhà cuối cùng: gợi ý số kế tiếp đúng chẵn/lẻ (hoặc theo khoảng cách nếu tuyến dùng phương pháp mét).
6. Trả về: số gợi ý, lý do giải thích bằng tiếng Việt ("Nhà nằm giữa số 13 và 15, phía lẻ, cách điểm đầu tuyến 245 m → đề xuất số phụ 13A"), danh sách phương án thay thế.
7. Cán bộ **xác nhận** thì lưu số, ghi lịch sử (ChangeType = Cấp mới, có ghi "Gợi ý tự động").

Viết **unit test** đủ các trường hợp: còn số trống, hết số, số phụ thứ 2, đầu tuyến, cuối tuyến, tuyến đảo chiều, bên chẵn.

### Phát hiện trùng số, sai quy tắc (tiêu chí 18, chấm điểm III.8, tình huống 9)
- **Cảnh báo tức thời** khi lưu hồ sơ (HS-02): trùng số trên cùng tuyến cùng cấp hẻm thì hiện cảnh báo đỏ ngay. Vẫn cho lưu dạng nháp nhưng gắn cờ.
- **Job rà soát toàn bộ** (chạy ngay khi có thay đổi + định kỳ mỗi đêm): sinh **danh sách cảnh báo** gồm Trùng số, Sai chẵn/lẻ, Sai thứ tự trên tuyến, Số phụ không có số chính, Nhà xa tuyến > 100 m. Có trạng thái xử lý (Mới, Đang xử lý, Đã xử lý, Bỏ qua kèm lý do). Mỗi cảnh báo bấm vào thì mở hồ sơ hoặc định vị trên bản đồ.

---

## 10. Biển số (BS), Khảo sát (KS), Thi công (TC), Hồ sơ hành chính (HC)

### BS-01..04 Biển số nhà [BB]
- **BS-01** Cấp biển theo 3 hình thức: cấp mới, cấp đổi, cấp lại. Cấp đổi hoặc cấp lại thì biển cũ tự chuyển sang Đã thu hồi.
- **BS-02** Xác nhận **Đã gắn** hoặc **Chưa gắn được** (bắt buộc lý do), kèm **ảnh hiện trường** và tọa độ (tình huống 10).
- **BS-03** Thu hồi, hủy biển, lưu lý do.
- **BS-04** Vòng đời: Đã cấp → Đã gắn → Đã thu hồi, xem dòng thời gian từng biển.
- Quản lý **biển tên đường**: danh sách, vị trí trên bản đồ, tình trạng, ảnh.

### KS-01..05 Quản lý khảo sát [BB]
- **KS-01** Tạo **đợt khảo sát** (thời gian bắt đầu, kết thúc); **vẽ phân vùng** trên bản đồ; gán tuyến vào phân vùng (chọn trên bản đồ hoặc danh sách).
- **KS-02** Giao nhiệm vụ cho cán bộ: phân vùng/tuyến, **chỉ tiêu số nhà**, hạn xử lý, ghi chú. Gửi thông báo đến app.
- **KS-03** Theo dõi trạng thái `Được giao → Đang thực hiện → Đã gửi → Hoàn thành | Cần làm lại`; **dòng thời gian sự kiện** từng nhiệm vụ; thanh tiến độ (đã khảo sát / chỉ tiêu).
- **KS-04** **Nghiệm thu**: màn hình duyệt từng nhà (ảnh, tọa độ trên bản đồ mini, thông tin), nút **Đạt** / **Khảo sát lại** (bắt buộc lý do). Hỗ trợ nghiệm thu hàng loạt. Kiểm soát chất lượng: cảnh báo ảnh thiếu loại bắt buộc, độ chính xác GPS kém hơn ngưỡng, vị trí ngoài phân vùng.
- **KS-05** Lịch sử và thống kê: lọc phạm vi **cá nhân / toàn hệ thống**, khoảng thời gian, xã, ấp, cán bộ. **Biểu đồ số nhà khảo sát theo ngày + đường trung bình động 7 ngày**. **So sánh kế hoạch với thực hiện** (`daily_plans`). **Xuất Excel 3 mẫu**: (1) Tổng hợp, (2) Theo ấp/khu phố, (3) Chi tiết từng hộ.

### TC-01..03 Thi công gắn biển [BB]
Tương tự khảo sát: đợt thi công, phân vùng, giao tuyến; theo dõi người nhận, tiến độ, kết quả từng nhà, nhật ký sự kiện; nghiệm thu hoặc yêu cầu thi công lại; thống kê tiến độ gắn biển.

### HC-01..03 Hồ sơ hành chính [BB]
- **HC-01** Tiếp nhận 4 loại: cấp số nhà mới, điều chỉnh số nhà, cấp lại, xác nhận số nhà. Tự sinh **`HS-YYYY-nnnnnn`**. Đính kèm tài liệu số hóa. In **phiếu tiếp nhận** có mã tra cứu.
- **HC-02** Quy trình **8 bước**: Tiếp nhận → Phân công → Thẩm định → Khảo sát → Duyệt/Cấp số → Cấp biển → Trả kết quả, nhánh Từ chối. Mỗi bước có **người xử lý, thời hạn**; **cảnh báo sắp đến hạn và trễ hạn** (tô màu, thông báo, tiêu chí 21). **Mở lại hồ sơ** (quyền `dossier.reopen`, bắt buộc lý do). Bước "Khảo sát" có thể tạo nhiệm vụ khảo sát cho app mobile. Bước "Duyệt/Cấp số" dùng chức năng gợi ý số.
- **HC-03** Liên kết hồ sơ hành chính ↔ hồ sơ số nhà (tạo mới hoặc chọn có sẵn); tệp đính kèm theo bước; ghi chú; lịch sử xử lý.
- **In giấy chứng nhận số nhà theo mẫu** (chấm điểm III.16, 3 điểm):
  - Mẫu PDF bằng QuestPDF, **bố cục bám mẫu tại phụ lục TT 08/2024/TT-BXD**. Để mẫu dạng template cấu hình được (tiêu đề, cơ quan cấp, chức danh người ký), có ảnh vị trí trên bản đồ và QR.
  - **Hỗ trợ ký số** qua interface `IDigitalSignatureProvider`, làm 3 cách:
    - (a) **tải lên PDF đã ký** bằng USB token;
    - (b) **provider ký số từ xa** (khung tích hợp VNPT SmartCA / Viettel MySign, cấu hình URL và khóa);
    - (c) **provider giả lập cho môi trường demo**: ký PDF bằng chứng thư tự tạo (iText/PdfSharp), hiển thị khung chữ ký.
  - Kiểm tra chữ ký hợp lệ khi xem file.

---

## 11. Thông báo, nhắc việc, báo cáo (TB, BC) và các báo cáo theo tiêu chí

- **TB-01** Chuông thông báo: số chưa đọc, danh sách, đánh dấu đã đọc một hoặc tất cả, bấm để mở đúng đối tượng. Dùng chung API cho Web và Mobile. Realtime bằng **SignalR** (web) và polling hoặc FCM (mobile, tùy chọn).
- **TB-02** Nhắc việc thủ công (chọn người, nội dung, hạn). **Job Hangfire mỗi giờ** rà nhiệm vụ và hồ sơ hành chính **sắp đến hạn (24 giờ) hoặc quá hạn**, gửi thông báo cho người xử lý và cấp trên.
- **BC-01 Bảng điều khiển tổng quan**: số hộ, số nhà, tiến độ khảo sát, tiến độ đánh số, tiến độ gắn biển, tỷ lệ hoàn thành nhiệm vụ, số đợt triển khai, số phương án, hồ sơ hành chính đang xử lý/trễ hạn, **tuyến có nhiều nhà nhất**, bản đồ chuyên đề mini. **Bấm từng chỉ số để xem danh sách chi tiết**. Cập nhật ngay sau phê duyệt (invalidate cache + SignalR).
- **BC-02 Báo cáo triển khai**: so sánh hồ sơ **nhập từ dữ liệu cũ** với **hồ sơ tạo mới**, theo khu phố, theo thời gian; xuất Excel.

Các báo cáo phải có (tiêu chí bắt buộc 15–20). Báo cáo nào cũng xem được dạng bảng và biểu đồ, **xuất Excel và PDF theo biểu mẫu**:
1. **Báo cáo số nhà**: tổng hợp theo trạng thái × loại số × địa bàn.
2. **Báo cáo theo khu phố**: số nhà, số hộ đã khảo sát, đã đánh số; bảng + **bản đồ chuyên đề**.
3. **Báo cáo theo tuyến đường**: số nhà, đã có số, chưa có số, biển đã gắn mỗi tuyến; kèm tìm kiếm và chỉ đường.
4. **Báo cáo trùng số, sai quy tắc**: danh sách cảnh báo (Mục 9).
5. **Báo cáo tiến độ khảo sát**: theo ngày, nhân viên, khu phố; **kế hoạch so với thực hiện**.
6. **Báo cáo tiến độ đánh số và gắn biển**: theo khu phố, tuyến; dashboard.

**Xuất dữ liệu bản đồ**: lớp nhà, tuyến đường, ranh giới ra **GeoJSON** (và Shapefile/KML nếu dễ) theo bộ lọc (tình huống 12). **Nhập GeoJSON** ở DM-06.

---

## 12. Ứng dụng di động hiện trường (DD) — Flutter

Một codebase Flutter, build ra **Android** (bản chính, có offline) và **Web PWA** (cho iOS, online là đủ; tối thiểu cache shell + dữ liệu xem gần nhất). Dùng chung API và tài khoản với web.

- **DD-01** Đăng nhập (chung tài khoản), lưu phiên an toàn, đăng nhập lại bằng refresh token. Menu hiển thị **theo quyền**: Khảo sát, Thi công hoặc cả hai.
- **DD-02** Trang tổng quan: chỉ số cá nhân (nhiệm vụ đang làm, số nhà đã khảo sát hôm nay/tuần, số nhà cần khảo sát lại, biển cần gắn, số bản ghi chờ đồng bộ) + lối tắt.
- **DD-03** Bản đồ: điểm đánh dấu màu theo trạng thái, gom cụm, lọc, **định vị GPS**, tra cứu nhà lân cận, hiển thị phân vùng được giao. **Tải trước tile bản đồ nền cho phân vùng được giao** (offline tile cache, `flutter_map_tile_caching`) để dùng khi mất mạng.
- **DD-04** Nhiệm vụ khảo sát: danh sách nhiệm vụ, **Bắt đầu** nhiệm vụ, **Gửi kết quả**, **Báo cáo vấn đề**, xem dòng thời gian và phản hồi nghiệm thu, **danh sách nhà cần khảo sát lại** (chỉ sửa được những nhà này, HS-10).
- **DD-05** Biểu mẫu khảo sát:
  - Lấy tọa độ GPS (hiện độ chính xác, cảnh báo nếu kém hơn ngưỡng) **hoặc** chọn vị trí trên bản đồ.
  - Chụp ảnh hoặc chọn từ thư viện, chọn loại ảnh (bắt buộc ảnh mặt tiền).
  - Chọn dữ liệu từ danh mục (đã đồng bộ về máy).
  - **Gợi ý chủ hộ/nhà ở gần trong bán kính 30 m** để tránh tạo trùng, tính offline từ dữ liệu cục bộ.
  - **Gợi ý tên đường** (tuyến gần nhất theo GPS + tìm kiếm không dấu).
  - Nút **"Gợi ý số nhà"** (online gọi API; offline chạy cùng thuật toán trên dữ liệu cục bộ, đánh dấu "cần xác nhận lại").
  - Validate giống web.
- **DD-06** **Lưu ngoại tuyến và đồng bộ** (2,5 điểm trình diễn, làm kỹ nhất):
  - Mọi thao tác ghi đều **lưu vào SQLite trước** (offline-first), đưa vào hàng đợi `sync_queue` (thao tác, payload, ảnh đính kèm dạng file cục bộ).
  - **Trạng thái từng bản ghi**: `Chờ` → `Đang đồng bộ` → `Đã đồng bộ` | `Lỗi` (kèm thông báo lỗi). Màn hình "Đồng bộ" liệt kê, có nút **Đồng bộ lại** từng bản ghi hoặc tất cả.
  - **Tự động đồng bộ** khi có mạng trở lại (`connectivity_plus` + thử gọi `/health`), kèm retry với exponential backoff.
  - Đồng bộ ảnh bằng upload chunk/multipart, **idempotent**: client gửi `Idempotency-Key` = UUID bản ghi, server không tạo trùng khi gửi lại.
  - **Xung đột**: gửi kèm phiên bản (`xmin`) đã tải. Server trả 409 thì đánh dấu `Lỗi – Xung đột`, hiện so sánh dữ liệu máy / dữ liệu máy chủ, cho chọn giữ bản nào.
  - Kéo dữ liệu về (pull): nhiệm vụ, nhà trong phân vùng được giao, danh mục, cấu hình; đồng bộ tăng dần theo `updatedSince`.
  - Chỉ báo trạng thái mạng và số bản ghi chờ luôn hiện trên thanh trên cùng.
- **DD-07** Tra cứu hồ sơ; **quét mã QR** trên biển hoặc tem để mở đúng hồ sơ; danh sách biển số cần xử lý.
- **DD-08** Thi công gắn biển: xác nhận **Đã gắn** hoặc **Chưa gắn được** + lý do; chụp ảnh hiện trường; gửi kết quả (hoạt động offline như DD-06).
- **DD-09** Thông báo; đổi mật khẩu; đăng xuất (thu hồi phiên trên server, xóa dữ liệu nhạy cảm cục bộ nếu người dùng chọn).
- **DD-10** [KK] **Đóng gói theo đơn vị triển khai**: dùng **Flutter flavors**. Mỗi xã một `applicationId`, tên app, icon, logo, URL API riêng. Script `build_flavor.ps1 <MaXa>`.

Yêu cầu chung mobile: tiếng Việt, sáng/tối, Android 8+, thao tác được bằng một tay ngoài trời (nút lớn, tương phản cao).

---

## 13. Cổng tra cứu công khai (CK) và tiếp nhận ý kiến người dân

- **CK-01** Người dân quét QR thì mở `/q/{QrToken}` **không cần đăng nhập**. **Chỉ hiển thị**: số nhà, tên đường, khu phố, xã/phường, tỉnh, vị trí trên bản đồ, nút **Chỉ đường** (đến nhà này). **Tuyệt đối không trả về** họ tên, CCCD, SĐT, ghi chú nội bộ, lịch sử thay đổi. Dùng DTO riêng cho cổng; viết **test tự động** khẳng định response không chứa các trường này.
- Tra cứu theo địa chỉ: tìm số nhà + tên đường thì ra vị trí và chỉ đường.
- **Gửi đề nghị cấp số / phản ánh sai sót** (chấm điểm III.15): form chọn loại, nội dung, ảnh, SĐT liên hệ tùy chọn, CAPTCHA đơn giản + rate limit. Nhận **mã tra cứu**. Trang **tra cứu kết quả xử lý** theo mã. Có kết quả thì thông báo (hiện trên trang tra cứu; SMS/Zalo/email qua interface `INotificationChannel`, bản demo dùng email hoặc log).
- Header bảo mật (CSP, HSTS), không index các trang `/q/*` (robots noindex).

---

## 14. Thứ tự build (giai đoạn) — ƯU TIÊN KỊCH BẢN TRÌNH DIỄN

Làm tuần tự. Mỗi giai đoạn: code → test → cập nhật `CLAUDE.md`, `docs/` → commit → báo cáo ngắn những gì đã chạy được.

1. **Nền tảng**: repo, docker-compose (PostGIS, MinIO, API, web, nginx), Clean Architecture, auth đầy đủ QT-01 (refresh rotation + reuse detection), người dùng/vai trò/quyền/phạm vi (QT-02..06), audit interceptor (QT-07), layout web tiếng Việt sáng/tối.
2. **Danh mục + bản đồ**: đơn vị hành chính, tuyến đường + vẽ tuyến (DM-01..05), bản đồ nền + dự phòng, hiển thị điểm theo bbox + cluster (BD-01..04), cấu hình (QT-08, QT-09), công cụ nhập tuyến từ OSM.
3. **Hồ sơ số nhà**: HS-01..10 đầy đủ, ảnh MinIO, lịch sử, khóa 48 giờ, giai đoạn duyệt, QR, xuất Excel; nhập Excel/CSV/GeoJSON có wizard ánh xạ (DM-06) + đối soát tên đường.
4. **Quy tắc đánh số**: tính `ChainageM`/`ComputedSide`, **gợi ý số nhà**, **phát hiện trùng/sai quy tắc**, phương án đánh số PA-01..04. Unit test kỹ.
5. **App mobile**: đăng nhập, bản đồ, biểu mẫu khảo sát, **offline + đồng bộ** (DD-01..07), quét QR.
6. **Khảo sát + thi công + biển số**: KS-01..05, TC-01..03, BS-01..04, DD-08.
7. **Dashboard, báo cáo, thông báo**: BC-01, BC-02, 6 báo cáo theo tiêu chí, bản đồ chuyên đề, TB-01, TB-02, chỉ đường OSRM.
8. **Cổng công khai + hồ sơ hành chính**: CK-01, phản ánh và đề nghị của người dân, HC-01..03, in giấy chứng nhận + ký số.
9. **Vận hành**: sao lưu/phục hồi, giám sát (QT-10), API tích hợp LGSP, PWA, flavors (DD-10), hardening bảo mật, tài liệu, Playwright E2E cho 14 tình huống.

---

## 15. Kịch bản trình diễn bắt buộc — tiêu chí nghiệm thu (Playwright E2E)

Viết thư mục `e2e/demo/` gồm **14 test** tương ứng. Mỗi test chạy được độc lập trên dữ liệu seed. Kèm file `docs/KICH_BAN_TRINH_DIEN.md` ghi **từng bước bấm** cho người trình diễn, ước lượng thời gian (tổng ≤ 75 phút, chừa 15 phút cho câu hỏi ngẫu nhiên).

| # | Tình huống | Điều phải chứng minh |
|---|---|---|
| 1 | Tạo hồ sơ nhà chưa có số | Có chủ hộ/người đại diện, địa chỉ hiện trạng, vị trí trên bản đồ, hình ảnh |
| 2 | Cập nhật địa chỉ cũ và mới | Lưu đồng thời cả hai, hiện **lịch sử thay đổi** |
| 3 | Khảo sát bằng thiết bị di động | Ghi thông tin, ảnh, tọa độ; **tắt mạng giữa chừng**; bật lại thì tự đồng bộ về web, thấy ngay trên bản đồ (test bằng integration test của sync API + hướng dẫn thao tác tay trên điện thoại) |
| 4 | Chuyển hồ sơ sang kiểm tra | Đúng vai trò, trạng thái, người tiếp nhận nhận được thông báo |
| 5 | Trả lại hồ sơ sai để hiệu chỉnh | Có lý do, thông báo, lịch sử xử lý |
| 6 | Phê duyệt | Chỉ người có thẩm quyền mới duyệt được (đăng nhập user khảo sát thì không thấy nút, gọi API nhận 403) |
| 7 | Tra cứu đa điều kiện | Theo số nhà, người đại diện, khu phố, tuyến đường |
| 8 | Bản đồ và chỉ đường | Chọn nhà bất kỳ, hiển thị vị trí, chỉ đường đến nhà |
| 9 | Phát hiện trùng số | Nhập 2 nhà trùng số cùng tuyến thì tự động cảnh báo |
| 10 | Cập nhật tình trạng biển | Cập nhật biển số nhà đã lắp |
| 11 | Báo cáo tiến độ | Dashboard theo khu phố **cập nhật ngay sau khi phê duyệt** |
| 12 | Xuất danh sách | Xuất Excel theo địa bàn/trạng thái; xuất lớp bản đồ GeoJSON |
| 13 | Kiểm tra nhật ký | Xác định người, thời điểm, nội dung thao tác |
| 14 | Gợi ý số nhà tự động | Thêm nhà xen giữa hai nhà đã có số → đề xuất **số phụ đúng quy tắc** → cán bộ xác nhận → lưu lịch sử |

Ngoài 14 tình huống, chuẩn bị sẵn cho **thao tác ngẫu nhiên** của tổ chuyên gia. Mọi màn hình phải thao tác được trên dữ liệu mới vừa nhập, không phụ thuộc dữ liệu cứng.

**Chế độ trình diễn**: nút "Đặt lại dữ liệu demo" (chỉ có khi `ASPNETCORE_ENVIRONMENT=Demo`) để khôi phục trạng thái seed trong < 30 giây. Lệnh `tools/seed` cũng có thể **nạp bộ dữ liệu giả lập của bên mời thầu** qua DM-06.

---

## 16. Dữ liệu seed demo

- Đơn vị: **Phường Tân An, tỉnh Tây Ninh** (khu vực trung tâm khoảng `10.535 N, 106.413 E`; kiểm tra lại bằng OSM). 8 khu phố (ranh giới đa giác giả lập hợp lý).
- Tuyến đường: lấy **tuyến thật từ OSM** trong bbox phường bằng công cụ `tools/osm-streets-import`; nếu không có mạng thì sinh 30 tuyến giả lập (đường + hẻm).
- ~3.000 hồ sơ nhà dọc các tuyến (cách tuyến 8–20 m, hai bên), tên chủ hộ giả lập, **CCCD/SĐT giả** (không dùng số thật). Trạng thái đa dạng. Có sẵn một số **trường hợp lỗi** để demo rà soát: trùng số, sai chẵn/lẻ, sai thứ tự, số phụ.
- Có ảnh mẫu (ảnh nhà tự tạo/không bản quyền) gắn cho một phần hồ sơ.
- Đợt khảo sát, phân vùng, nhiệm vụ đang chạy; kế hoạch theo ngày 30 ngày; hồ sơ hành chính ở nhiều bước (có hồ sơ trễ hạn).
- Tài khoản demo cho từng vai trò (`admin`, `lanhdao`, `diachinh`, `kiemtra`, `khaosat01`, `khaosat02`, `thicong01`, `kp1_canbo` cấp khu phố), mật khẩu ghi trong `docs/TAI_KHOAN_DEMO.md`.

---

## 17. Yêu cầu phi chức năng

1. **Kiến trúc**: nhiều lớp, REST API dùng chung cho Web và Mobile, PostgreSQL + PostGIS.
2. **Triển khai**: container trên hạ tầng chủ đầu tư (hoặc cloud đặt tại Việt Nam); dữ liệu và tệp đính kèm lưu tại máy chủ chủ đầu tư; **CI/CD tự động** (GitHub Actions: build, test, build image, deploy qua SSH; có cơ chế rollback image). Tài liệu `docs/TRIEN_KHAI.md` hướng dẫn cài trên 1 máy chủ Ubuntu 22.04/24.04 trong ≤ 1 giờ.
3. **An toàn thông tin**: các mục ở QT-01; RBAC + phạm vi dữ liệu; nhật ký; **HTTPS bắt buộc** (TLS 1.2+, HSTS); header bảo mật; chống CSRF với cookie; rate limit; mã hóa CCCD/SĐT khi lưu; secrets qua biến môi trường, không commit. Soạn sẵn `docs/HO_SO_DE_XUAT_CAP_DO.md` (khung thuyết minh hồ sơ đề xuất cấp độ theo Nghị định 85/2016 và Thông tư 12/2022/TT-BTTTT, cấp độ do chủ đầu tư xác định) và `docs/PHUONG_AN_XU_LY_SU_CO.md`.
4. **Bảo vệ dữ liệu cá nhân (NĐ 13/2023)**: ẩn PII trên cổng công khai; quyền `house.view_pii` riêng; che PII trong danh sách, xuất file, nhật ký với người không có quyền; ghi nhật ký mỗi lần xem PII đầy đủ.
5. **Sao lưu, phục hồi**:
   - Job Hangfire **hằng ngày 01:00**: `pg_dump -Fc` + mirror bucket MinIO → thư mục backup (giữ 14 bản ngày, 8 bản tuần).
   - Màn hình quản trị: danh sách bản sao lưu, sao lưu ngay, tải về, **phục hồi** (có xác nhận 2 bước).
   - **Thử nghiệm phục hồi tự động hằng tuần** vào DB tạm, ghi kết quả.
   - Script dòng lệnh `tools/backup/backup.ps1|sh`, `restore.ps1|sh`.
6. **Hiệu năng**: bản đồ gom cụm, tải theo vùng; danh sách phân trang phía server; API danh sách P95 < 500 ms với 50.000 hồ sơ; index đầy đủ (GIST, trigram cho tìm kiếm tên, B-tree cho lọc).
7. **Tương thích**: Chrome/Edge/Firefox/Safari bản hiện hành; Android 8+; PWA cài được trên iOS Safari.
8. **Giao diện**: tiếng Việt, Unicode TCVN 6909:2001, sáng/tối, responsive.
9. **Mở rộng**: vai trò, quyền, trạng thái, danh mục, mẫu in, quy tắc đánh số cấu hình được, không sửa code. Hỗ trợ **nhiều xã/phường trên cùng một hệ thống** (multi-unit theo `CommuneId`) để mở rộng không phải đổi kiến trúc.

---

## 18. API tích hợp LGSP và CSDL quốc gia về dân cư (tiêu chí 22, Nhóm 5)

- Nhóm endpoint `/api/integration/v1/` xác thực bằng **OAuth2 client credentials** hoặc **API key** (`api_clients`, có scope, có nhật ký gọi).
- Dịch vụ tối thiểu:
  - `GET addresses` (danh sách địa chỉ số nhà, phân trang, lọc theo đơn vị, `updatedSince`);
  - `GET addresses/{houseCode}`;
  - `GET streets`;
  - `GET admin-units`;
  - `POST address-lookup` (tra cứu theo chuỗi địa chỉ);
  - `GET changes?since=` (biến động địa chỉ, phục vụ đồng bộ);
  - webhook đăng ký nhận biến động (tùy chọn).
- **Định dạng chia sẻ cho CSDL quốc gia về dân cư** theo Công văn 9537/BXD-QLN: thiết kế DTO `NationalAddressDto` gồm mã định danh số nhà, số nhà, tên đường, mã đơn vị hành chính (theo danh mục ĐVHC chuẩn), tọa độ, trạng thái, ngày hiệu lực. Ghi chú trong code: *cần cập nhật theo đặc tả chính thức khi có*.
- `docs/API.md`: danh sách dịch vụ, tham số, ví dụ request/response, mã lỗi. Kèm **Postman collection**. OpenAPI JSON xuất ra `docs/openapi.json`.

---

## 19. Tài liệu bàn giao (thư mục `docs/`)

- `HDSD_QuanTri.md`, `HDSD_CanBoDiaChinh.md`, `HDSD_CanBoKiemTra_LanhDao.md`, `HDSD_CanBoKhaoSat_App.md`, `HDSD_ThiCong_App.md`, `HDSD_CongTraCuu.md` (hướng dẫn theo từng vai trò, có ảnh chụp màn hình; tạo ảnh bằng Playwright).
- `TRIEN_KHAI.md`, `SAO_LUU_PHUC_HOI.md`, `CAU_TRUC_CSDL.md` (sinh từ schema: bảng, cột, kiểu, mô tả, ERD dạng Mermaid), `MA_TRAN_PHAN_QUYEN.md` (sinh tự động từ seed), `API.md`, `KICH_BAN_TRINH_DIEN.md`, `TAI_KHOAN_DEMO.md`.
- `DOI_CHIEU_YEU_CAU.md`: bảng **mã chức năng (QT-01…CK-01) → màn hình/API/test tương ứng → trạng thái**. Dùng làm phụ lục thuyết minh kỹ thuật trong E-HSDT.

---

## 20. Định nghĩa "Xong" (Definition of Done)

Một chức năng chỉ được coi là xong khi:
- [ ] Chạy end-to-end trên docker-compose với dữ liệu seed, **không mock**.
- [ ] Kiểm tra quyền và phạm vi dữ liệu ở API.
- [ ] Có ghi nhật ký (nếu là thao tác thay đổi dữ liệu).
- [ ] Giao diện tiếng Việt, đúng ở cả chế độ sáng và tối.
- [ ] Có test (unit/integration; E2E nếu thuộc 14 tình huống).
- [ ] Cập nhật `DOI_CHIEU_YEU_CAU.md`.

Khi gặp chỗ nghiệp vụ chưa rõ (ví dụ chi tiết mẫu giấy chứng nhận, quy tắc số phụ theo TT 08/2024), **làm theo phương án cấu hình được với giá trị mặc định hợp lý, ghi TODO kèm câu hỏi vào `docs/CAU_HOI_NGHIEP_VU.md`** rồi tiếp tục, không dừng lại chờ.
