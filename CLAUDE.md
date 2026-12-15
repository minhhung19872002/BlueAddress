# BlueAddress — quy ước dự án

Spec gốc: `BlueAddress_Prompt_Claude_Code.md` (SPEC). Build theo thứ tự giai đoạn ở Mục 14. Giữ nguyên mã chức năng (QT-01, HS-03…) trong comment, tên test, tài liệu.

## Cấu trúc
- `backend/` .NET 10, Clean Architecture: `Domain` (entity, enum, quyền `Perms`), `Application` (interface, thuật toán đánh số thuần `Numbering/*`, `Features/*Service` tự đăng ký DI), `Infrastructure` (EF Core + PostGIS, interceptor nhật ký, bảo mật, MinIO, OSRM, xuất Excel/PDF, seed), `Api` (controllers, `[HasPermission]`, ProblemDetails, Hangfire).
- `web/` React 18 + Vite + TS + AntD 5 (quản trị). `portal/` cổng công khai. `mobile/` Flutter. `e2e/` Playwright. `tools/`, `docs/`.

## Lệnh
```
docker compose -f docker-compose.dev.yml up -d          # PostGIS :56432, MinIO :19000
cd backend && dotnet build && dotnet run --project src/BlueAddress.Api --launch-profile http   # API :5080 (tự migrate + seed)
cd backend && dotnet test                                # unit + integration (Testcontainers PostGIS)
cd web && npm run dev                                    # :5173, proxy /api /hubs → :5080
cd web && npx tsc -b && npm test
dotnet ef migrations add <Name> -p src/BlueAddress.Infrastructure -s src/BlueAddress.Api -o Persistence/Migrations
```
Tài khoản demo: xem `docs/TAI_KHOAN_DEMO.md` (mật khẩu chung `BlueAddress@2026`).

## Quy ước
- Enum lưu dạng chuỗi tiếng Anh; nhãn tiếng Việt ở `Domain/Enums.cs` `EnumLabels` (API `/api/v1/meta/enums`).
- Khóa chính UUIDv7 (`Guid.CreateVersion7()`), xóa mềm qua `ISoftDelete` (interceptor đổi Deleted → IsDeleted), concurrency `xmin` (`AuditableEntity.Version`).
- Phạm vi dữ liệu QT-06: global query filter trong `AppDbContext` (Scope*). Cổng công khai / job / API tích hợp gọi `db.EnterSystemScope()` và tự giới hạn trường.
- PII (CCCD, SĐT): `IPiiProtector` AES-256-GCM + HMAC hash để tìm chính xác. Không bao giờ ghi giá trị thật vào nhật ký.
- Lỗi nghiệp vụ: `throw new BusinessException("HS_NUMBER_LOCKED", "thông điệp tiếng Việt", 4xx)`.
- Không dùng MediatR (v13+ là thương mại): Application dùng service class; FluentValidation cho validate.
- QuestPDF: chỉ dùng font `Lato` (đi kèm, có tiếng Việt); không dùng ký tự ngoài font.
- Windows: cổng 5xxxx một số bị Hyper-V giữ (xem `netsh int ipv4 show excludedportrange`).
- PII hiển thị luôn bị che (danh sách, chi tiết); giá trị đầy đủ chỉ qua `GET /houses/{id}/pii` (ghi nhật ký `ViewPii`).
- Tham số `[FromQuery]` kiểu đối tượng KHÔNG đặt tên `q` (trùng query key `q` → binder coi là prefix, mọi bộ lọc bị bỏ qua). Dùng `qp`/`listQuery`.
- Bản đồ web: `components/map/BaseMap.tsx` (nền theo cấu hình, tự chuyển nền dự phòng khi >30% tile lỗi trong 10 s), `GeometryEditor.tsx` (terra-draw; tọa độ làm tròn 7 chữ số). MapLibre v6 cần `lib/maplibre.ts` (setWorkerUrl). Thêm layer sau khi dữ liệu về qua `whenStyleReady`. `window.__baMap` = bản đồ mới nhất (cho E2E).
- OSM tile có thể bị chặn ở một số mạng → nền dự phòng mặc định `esri-street`; Carto cần khóa.
- Seed demo (`Seed/DemoSeeder.cs`) chỉ chạy khi chưa có tuyến/nhà; reset dev: `docker compose -f docker-compose.dev.yml down -v`.
- Nhập tuyến OSM: `tools/osm-streets-import` → `POST /streets/import-geojson`.
- DM-06 nhập dữ liệu: `Infrastructure/Import` (`TabularReader` xlsx/csv/geojson, tự nhận dòng tiêu đề; `ImportService` ghép cột tự động theo từ đồng nghĩa không dấu, kiểm tra, nhập, tệp lỗi, hoàn tác lô). Tên đường lạ lưu `RawStreetName` → DM-03 `/street-reconcile` gán tuyến + lưu alias.
- §9 kiểm tra quy tắc: `Services/RuleCheckService` (Hangfire `rule-check` 01:00 giờ VN + `POST /warnings/run`); fingerprint ổn định, tự đóng khi hết vi phạm, cờ `House.HasRuleWarning`. Khi hồ sơ nhà đổi, `AuditInterceptor` gọi `RuleCheckTrigger` → `RuleCheckWorker` chạy lại (gom 30 s, `Jobs:RuleCheckDebounceSeconds`).
- PA-01..04: thuật toán thuần `Numbering/PlanEngine` (sinh số, kiểm tra), `Features/Plans/PlanService` (thêm nhà theo phạm vi/khoanh vùng, sửa tay `IsManualOverride`, trình/duyệt; phê duyệt trong 1 transaction: số chính thức + lịch sử + biển số). Một nhà chỉ thuộc 1 phương án đang mở.
- AntD locale: import `antd/es/locale/vi_VN` (bản `antd/locale/...` là CJS, bị bọc `default` → giao diện ra tiếng Anh).
- DD-01..07 mobile (`mobile/`, xem `mobile/README.md`): offline-first SQLite + `sync_queue`; API riêng `GET /mobile/bootstrap`, `GET /mobile/houses?since=&after=` (keyset, `nextSince` lùi 5 s → client upsert theo id); đẩy qua API sẵn có với `Idempotency-Key`. Thuật toán gợi ý số có bản Dart `mobile/lib/domain/numbering.dart` — sửa C# `Numbering/*` thì sửa cả bản Dart + test. Chạy web: `flutter run -d chrome --web-port 5090 --dart-define=API_URL=http://localhost:5080` (CORS dev `Cors:Origins`). Android SDK licenses chưa chấp nhận trên máy dev → chưa build APK.
- KS/TC/BS (giai đoạn 6): `Infrastructure/Services/FieldService` (đợt, phân vùng PostGIS, nhiệm vụ, nghiệm thu + kiểm soát chất lượng, thống kê KS-05 có TB động 7 ngày), `PlateService` (vòng đời biển; xác nhận gắn idempotent theo `ClientId` = id sự kiện). API `FieldControllers.cs`. Web `pages/field/*`, `pages/plates/PlatesPage.tsx`; ảnh có token dùng `components/AuthImage`. Mobile tab Nhiệm vụ: `core/tasks.dart` (cache `kv`, thao tác qua `sync_queue` kind `task.action` / `plate.install` multipart).
- Navigation EF tới `User` phải khai báo FK rõ (`HasForeignKey`) khi tên cột khác quy ước, nếu không EF tạo cột ẩn và navigation luôn null.
- Commit theo giai đoạn, push `origin main`.
- BC/BD/TB-02 (giai đoạn 7): `Infrastructure/Services/ReportService` (BC-01 `/reports/dashboard`, BC-02 + 6 báo cáo `/reports/{key}` → `ReportTable` chung: cột có kind, chart, ids để bấm xem chi tiết, sections), xuất `Export/ReportExport` (Excel mỗi bảng 1 sheet, PDF có quốc hiệu + ký). `MapService`: `/map/nearby` (ST_DWithin geography rồi lọc phạm vi EF), `/map/zones` (BD-05), `/map/export?layer=&format=geojson|kml`, `/map/route` (OSRM, thiếu điểm đi = `OfficeLocation`). `DeadlineReminderJob` Hangfire mỗi giờ (`Jobs:DeadlineCron`), chống trùng theo Link+Type 23 h. Web: `components/map/choropleth.tsx` dùng chung Dashboard/Reports/Map; MapPage có bảng bên phải (danh sách theo vùng nhìn, lân cận, chỉ đường).
- HC/CK (giai đoạn 8): `Services/DossierService` (luồng 7 bước Receive→Assign→Appraise→Survey→ApproveNumber→IssuePlate→Return; bước Survey/IssuePlate được bỏ qua kèm ghi chú; số `HS-YYYY-nnnnnn` theo sequence năm; hạn trả theo ngày làm việc, chưa tính lễ), `Export/DossierPdf` (phiếu tiếp nhận, GCN số nhà + sơ đồ vị trí SkiaSharp + QR). Ký số `Signing/PdfSigning.cs`: `demo` (chứng thư tự tạo lưu `system/demo-signing.pfx`) / `remote` (`Signing:Remote:Url` → `/sign-hash`), kiểm tra chữ ký `PdfSignatureVerifier`. **PDFsharp ghim 6.2.4 (MIT) — KHÔNG nâng lên 6.5+ (AGPL/thương mại, ném PdfSharpLicenseException).** Cổng công khai `portal/` (Vite base `/tra-cuu/`, :8480) gọi `PublicController` `/api/v1/public/*` (AllowAnonymous, rate limit, X-Robots-Tag noindex, chỉ 9 trường không PII); phản ánh → `FeedbackService` (web `/feedback`). QR biển trỏ `{PortalUrl}/q/{QrToken}`.
- Giai đoạn 9 (vận hành): `Services/BackupService` (pg_dump qua `docker exec` ở dev / `pg_dump` trong image API, sao MinIO, giữ 14 ngày/8 tuần, phục hồi 2 bước lọc EXTENSION/SCHEMA khỏi TOC, thử nghiệm phục hồi hằng tuần vào DB tạm; job `Running` quá 2 h → `Failed`). CLI: `tools/backup/backup|restore.sh|ps1`. `MonitorService` (`/system/status`, telemetry kind `api`/`tilefail`/`job`) + HealthChecks `/health`, `/health/ready`. `IntegrationService` + `IntegrationAuth` (API LGSP: `X-Api-Key: id.secret` hoặc OAuth2 client_credentials, scope `*.read`, `NationalAddressDto` không PII); tài liệu `docs/API.md`.
- Triển khai: `docker-compose.yml` (image `${REGISTRY}/x:${IMAGE_TAG}`, env từ `.env`, xem `.env.example`), gateway `deploy/nginx/` (`nginx.conf` TLS, `nginx.http.conf` chỉ cho CI), `deploy/deploy.sh` (sao lưu → pull → up → **reload nginx** (nginx resolve IP upstream lúc khởi động) → chờ `/health/ready` → lùi `IMAGE_TAG`). Nginx tĩnh phải khai báo `.mjs` = `application/javascript` (worker module MapLibre; thiếu thì `nosniff` chặn → bản đồ không tải). CI `.github/workflows/ci.yml`: backend, web/portal, mobile, e2e (dựng toàn stack + Playwright), images (GHCR), deploy (`vars.DEPLOY_ENABLED`).
- E2E `e2e/` (Playwright, kịch bản §15 `demo/01..14`; ảnh HDSD `docs/screenshots.spec.ts` → `docs/images/hdsd`): `cd e2e && PW_CHANNEL=chrome npx playwright test --project=demo` (BASE_URL mặc định :5173). Giới hạn đăng nhập 20/phút → chạy API với `RateLimit__LoginPerMinute=300` (compose: `LOGIN_RATE_PER_MINUTE`). Chọn select AntD bằng `lib/ui.ts` `pick()`; tên nút có kèm icon → dùng `button()`. Dữ liệu tạo qua API (`lib/api.ts` `testStreet()` tạo tuyến riêng) → test độc lập.
- Tham số `IFormFile`: KHÔNG gắn `[FromForm]` (Swashbuckle lỗi 500 khi sinh swagger). Sinh tài liệu: `python tools/docs-gen/gen_docs.py` (API chạy + docker postgis) → `openapi.json`, Postman, `CAU_TRUC_CSDL.md`, `MA_TRAN_PHAN_QUYEN.md`. Đối chiếu yêu cầu: `docs/DOI_CHIEU_YEU_CAU.md`.
- DD-10 flavor: `mobile/flavors/<MÃ>.json` (+ `<MÃ>/logo.png`) → `mobile/tools/build_flavor.ps1|sh <MÃ> [-SkipApk]`; Android `productFlavors` sinh từ JSON. PWA: `mobile/web/sw.js` cache shell, bỏ qua `/api`, `/hubs`.
