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
- Commit theo giai đoạn, push `origin main`.
