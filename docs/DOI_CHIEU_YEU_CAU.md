# Đối chiếu yêu cầu — chức năng ↔ màn hình / API / kiểm thử

Phụ lục thuyết minh kỹ thuật (E-HSDT). Trạng thái: **Đạt** = chạy end-to-end trên docker-compose với dữ liệu seed, kiểm tra quyền/phạm vi ở API, có nhật ký, giao diện tiếng Việt sáng/tối, có kiểm thử (SPEC §20).

Ký hiệu kiểm thử: `IT:` integration test (`backend/tests/BlueAddress.IntegrationTests`, PostGIS thật qua Testcontainers), `UT:` unit test, `E2E-nn`: kịch bản Playwright `e2e/demo/nn-*.spec.ts` (§15), `FT:` Flutter test (`mobile/test`), `VT:` vitest.

## Quản trị hệ thống (QT)

| Mã | Chức năng | Màn hình (web) | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| QT-01 | Đăng nhập, xác thực, xoay vòng refresh token, phát hiện dùng lại, khóa tài khoản, chính sách mật khẩu | `/login` | `POST /auth/login`, `/auth/refresh`, `/auth/logout` | IT: QT01_* (5 test); E2E: mọi kịch bản đăng nhập qua giao diện | Đạt |
| QT-02 | Tài khoản cá nhân, đổi mật khẩu, phiên | `/profile` | `GET/PUT /me`, `/auth/change-password`, `/me/sessions` | IT: QT01_Login_returns_tokens_and_me_works | Đạt |
| QT-03 | Người dùng | `/admin/users` | `/users` | IT: QT06_*, QT05_* | Đạt |
| QT-04 | Phòng ban | `/admin/departments` | `/departments` | IT (CRUD qua seed) | Đạt |
| QT-05 | Vai trò, phân quyền, xuất ma trận | `/admin/roles` | `/roles`, `/roles/matrix/export` | IT: QT05_Permission_denied_returns_403, QT05_Permission_matrix_export_excel_and_pdf; E2E-06 | Đạt |
| QT-06 | Phạm vi dữ liệu theo địa bàn | `/admin/users` (phạm vi) | global query filter mọi API | IT: QT06_Hamlet_user_cannot_see_other_hamlet_house | Đạt |
| QT-07 | Nhật ký hệ thống (giá trị cũ/mới, che PII, xuất Excel) | `/admin/audit`, tab Lịch sử hồ sơ | `/audit-logs`, `/audit-logs/export` | IT: QT07_Audit_log_records_change_with_before_after; E2E-13 | Đạt |
| QT-08 | Cấu hình hệ thống, nhận diện, quy tắc đánh số | `/admin/settings` | `/settings`, `/config/public` | IT: S9_Suggest_number_between_neighbours (kiểu số phụ) | Đạt |
| QT-09 | Cấu hình bản đồ, nền dự phòng | `/admin/settings` (Bản đồ) | `/config/public` | VT; kiểm tra tay tự chuyển nền (`BaseMap.tsx`) | Đạt |
| QT-10 | Giám sát hệ thống | `/admin/monitor` | `/system/status`, `/system/telemetry`, `/health`, `/health/ready` | IT: QT10_status_reports_dependencies_and_telemetry | Đạt |

## Danh mục (DM)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| DM-01 | Đơn vị hành chính, ranh giới | `/admin-units` | `/admin-units`, `/admin-units/locate` | IT (seed + locate trong E2E-01) | Đạt |
| DM-02 | Đường/phố, hẻm/ngõ | `/streets` | `/streets`, `/streets/lite`, `/streets/export` | IT: DM02_Street_length_is_computed_and_reverse_flips_geometry | Đạt |
| DM-03 | Số hóa tuyến trên bản đồ, nhập OSM, đối soát tên | `/streets` (vẽ), `/street-reconcile` | `/streets/import-geojson`, `/imports/unmatched-streets`, `/imports/reconcile-streets` | UT: Street_key_strips_prefixes_and_accents; `tools/osm-streets-import` | Đạt |
| DM-04 | Loại công trình, hiện trạng sử dụng | `/catalogs` | `/catalogs/*` | IT (seed) | Đạt |
| DM-05 | Trạng thái hồ sơ (cấu hình được), biển tên đường | `/catalogs`, `/street-signs` | `/catalogs/record-statuses`, `/street-signs` | IT (seed) | Đạt |
| DM-06 | Nhập Excel/CSV/GeoJSON: ghép cột, kiểm tra, tệp lỗi, hoàn tác lô | `/import` | `/imports/*` | IT: DM06_Csv_import_validates_commits_writes_error_file_and_undoes, DM06_Surveyor_cannot_import; UT: DM06_* | Đạt |

## Hồ sơ số nhà (HS)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| HS-01 | Danh sách, tìm kiếm, lọc đa điều kiện | `/houses` | `GET /houses`, `/houses/kpis` | E2E-07 | Đạt |
| HS-02 | Lập, cập nhật, xóa hồ sơ | `/houses/new`, `/houses/:id/edit` | `POST/PUT /houses`, `POST /houses/delete` | IT: HS02_*; E2E-01, E2E-02 | Đạt |
| HS-03 | Kiểm soát sửa số (khóa 48 giờ, lý do), địa chỉ tự sinh | `/houses/:id/edit` | `PUT /houses/{id}` | IT: HS03_Number_locked_after_period_requires_special_permission_and_reason, HS03_Number_change_regenerates_auto_address_but_keeps_custom_one; E2E-02 | Đạt |
| HS-04 | Ảnh hiện trạng (nén, ảnh thu nhỏ) | `/houses/:id` tab Hình ảnh | `/houses/{id}/photos` | E2E-01, E2E-03 | Đạt |
| HS-05 | Tọa độ (GPS, chọn bản đồ, độ chính xác) | `/houses/new` | `PUT /houses/{id}/location` | E2E-01 | Đạt |
| HS-06 | Lịch sử thay đổi (số/địa chỉ, trường, vị trí) | tab Lịch sử | `/houses/{id}/history` | IT: QT07_*; E2E-02, E2E-14 | Đạt |
| HS-07 | Giai đoạn duyệt, thông báo | tab Lịch sử → Duyệt, menu Duyệt hồ sơ | `POST /houses/review` | IT: HS07_Review_flow_and_HS10_return_for_resurvey; E2E-04, 05, 06 | Đạt |
| HS-08 | Mã QR, in tem, mẫu biển | chi tiết hồ sơ | `/houses/{id}/qr.png`, `/houses/qr-labels`, `/houses/plate-designs` | IT: CK01_public_qr_* | Đạt |
| HS-09 | Xuất Excel (che PII), GeoJSON | `/houses` Xuất dữ liệu | `/houses/export`, `/houses/export.geojson` | IT: HS09_Export_masks_pii_without_permission; E2E-12 | Đạt |
| HS-10 | Đánh dấu khảo sát lại | chi tiết hồ sơ | `/houses/mark-resurvey` | IT: HS07_Review_flow_and_HS10_return_for_resurvey | Đạt |
| PII | Che CCCD/SĐT, xem đầy đủ có nhật ký (NĐ 13/2023) | chi tiết (biểu tượng mắt) | `GET /houses/{id}/pii` | UT: Masks_pii; IT: HS09_*, CK01_* | Đạt |

## Quy tắc đánh số, gợi ý số (§9), phương án (PA)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| §9 | Gợi ý số nhà (số chính, số phụ, đầu/cuối tuyến, theo mét) | form hồ sơ "Gợi ý số", app | `/houses/suggest-number` | UT: Free_number_between_neighbours, No_free_number_gives_sub_number_A, Second_sub_number_is_B_or_slash_2, Start_/End_of_street_*, Even_side_*, Empty_side_*, Reversed_street_*; IT: S9_Suggest_number_between_neighbours; FT: numbering_test; E2E-14 | Đạt |
| §9 | Phát hiện trùng/sai quy tắc tức thời + job hằng đêm | form hồ sơ, `/warnings` | `/houses/check-number`, `/warnings`, `/warnings/run` | IT: S9_Rule_check_flags_duplicate_and_parity_then_auto_resolves; E2E-09 | Đạt |
| PA-01 | Lập phương án | `/plans` | `/plans` | IT: PA01_04_Full_plan_flow | Đạt |
| PA-02 | Chọn nhà, sinh số tự động | `/plans/:id` | `/plans/{id}/houses`, `/plans/{id}/generate` | UT: PA02_* (4 test) | Đạt |
| PA-03 | Kiểm tra hợp lệ | `/plans/:id` | `/plans/{id}/validate` | UT: PA03_Validate_reports_all_rule_types | Đạt |
| PA-04 | Trình, phê duyệt (1 giao dịch: số chính thức + lịch sử + biển) | `/plans/:id` | `/plans/{id}/submit|approve` | IT: PA01_04_Full_plan_flow | Đạt |

## Bản đồ (BD)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| BD-01 | Bản đồ nền, dự phòng tự động | `/map` | `/config/public` | thủ công + đo lường `tilefail` | Đạt |
| BD-02 | Hiển thị hồ sơ, gom cụm, tải theo vùng, popup | `/map`, `/map?focus=` | `/houses/map` | E2E-03, E2E-08 | Đạt |
| BD-03 | Tra cứu lân cận, chỉ đường OSRM | `/map` (bảng phải, chuột phải) | `/map/nearby`, `/map/route` | IT: BD03_nearby_route_fallback_zones_and_layer_export; E2E-08 | Đạt |
| BD-04 | Định vị, danh sách đồng bộ vùng nhìn | `/map` | `/houses/map` | thủ công | Đạt |
| BD-05 | Phân vùng, tuyến, bản đồ chuyên đề, xuất lớp | `/map`, `/`, `/reports` | `/map/zones`, `/map/choropleth`, `/map/export` | IT: BD03_*; E2E-11 | Đạt |

## Khảo sát, thi công, biển số (KS, TC, BS)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| KS-01..05 | Đợt, phân vùng PostGIS, giao nhiệm vụ, trạng thái, nghiệm thu, thống kê (TB động 7 ngày) | `/campaigns`, `/tasks`, `/acceptance`, `/survey-stats` | `/campaigns`, `/tasks`, `/tasks/{id}/review`, `/field-stats` | IT: KS01_05_Survey_campaign_task_acceptance_and_stats; FT: tasks_test | Đạt |
| TC-01..03 | Đợt thi công, gắn biển, nghiệm thu, làm lại | `/campaigns`, app Nhiệm vụ | `/plates/{id}/install`, `/tasks/{id}/review` | IT: BS01_04_Plate_lifecycle_and_TC_install_task | Đạt |
| BS-01..04 | Cấp mới/đổi/lại, xác nhận gắn (ảnh, lý do), thu hồi, vòng đời | `/plates` | `/plates`, `/plates/{id}/install|revoke` | IT: BS01_04_*; E2E-10 | Đạt |

## Ứng dụng di động (DD)

| Mã | Chức năng | Màn hình (app) | API | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| DD-01 | Đăng nhập, lưu phiên an toàn (Keystore) | Đăng nhập | `/auth/login`, `/auth/refresh` | IT: QT01_* | Đạt |
| DD-02 | Tổng quan cá nhân | Tổng quan | `/mobile/bootstrap` | FT | Đạt |
| DD-03 | Bản đồ, gom cụm, bản đồ ngoại tuyến | Bản đồ | `/mobile/houses` | FT: offline_store_test | Đạt |
| DD-04 | Nhiệm vụ khảo sát | Tổng quan → Nhiệm vụ | `/tasks` | FT: tasks_test | Đạt |
| DD-05 | Biểu mẫu khảo sát (GPS, ảnh, gợi ý số ngoại tuyến) | Lập hồ sơ | `/houses`, `/houses/{id}/photos` | FT: numbering_test | Đạt |
| DD-06 | Lưu ngoại tuyến, đồng bộ, idempotency, xung đột | Tài khoản → Đồng bộ dữ liệu | `/mobile/houses?since=&after=`, `Idempotency-Key` | IT: DD06_Pull_pages_delta_and_idempotent_push; FT: sync_test; E2E-03 | Đạt |
| DD-07 | Tra cứu, quét QR | Tra cứu, Quét QR | `/houses/by-qr/{token}` | FT | Đạt |
| DD-08 | Thi công gắn biển | Nhiệm vụ gắn biển | `/plates/{id}/install` (multipart) | IT: BS01_04_* | Đạt |
| DD-09 | Thông báo, đổi mật khẩu, đăng xuất thu hồi phiên | Tài khoản | `/notifications`, `/auth/change-password`, `/auth/logout` | IT: QT01_* | Đạt |
| DD-10 | Đóng gói theo đơn vị (flavors), PWA iOS | — | — | `mobile/tools/build_flavor.ps1 TANAN` (đã chạy bản web); CI job `mobile` build APK | Đạt (APK build trong CI; máy dev chưa chấp nhận license Android SDK) |

## Báo cáo, thông báo (BC, TB)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| BC-01 | Bảng điều khiển (KPI, chuyên đề, tiến độ khu phố gồm phê duyệt) | `/` | `/reports/dashboard` | IT: BC01_dashboard_and_reports_with_excel_pdf_export; E2E-11 | Đạt |
| BC-02 | 7 báo cáo, bấm xem chi tiết, Excel/PDF có quốc hiệu | `/reports` | `/reports/{key}`, `/reports/{key}/export` | IT: BC01_*; E2E-12 | Đạt |
| TB-01 | Chuông thông báo thời gian thực (SignalR) | thanh tiêu đề, `/notifications` | `/notifications`, `/hubs/notifications` | E2E-04, E2E-05 | Đạt |
| TB-02 | Nhắc việc thủ công + job nhắc hạn | `/notifications` | `/reminders` | IT: TB02_deadline_job_notifies_once_per_day | Đạt |

## Hồ sơ hành chính, cổng công khai (HC, CK)

| Mã | Chức năng | Màn hình | API chính | Kiểm thử | Trạng thái |
|---|---|---|---|---|---|
| HC-01 | Tiếp nhận, phiếu tiếp nhận, số HS-YYYY-nnnnnn, hạn trả ngày làm việc | `/dossiers` | `/dossiers` | IT: HC01_03_full_flow_certificate_and_demo_signature | Đạt |
| HC-02 | Quy trình 7 bước + nhánh Từ chối, hạn, trễ hạn, mở lại | `/dossiers/:id` | `/dossiers/{id}/advance|reject|reopen` | IT: HC02_reject_requires_reason_and_list_flags_overdue | Đạt |
| HC-03 | Liên kết hồ sơ nhà, GCN (sơ đồ, QR), ký số demo/remote, kiểm tra chữ ký | `/dossiers/:id` | `/dossiers/{id}/certificate`, `/dossiers/{id}/sign`, `/dossiers/{id}/signature` | IT: HC01_03_* | Đạt |
| CK-01 | Cổng tra cứu, trang QR không PII, noindex | `/tra-cuu/` | `/public/*` | IT: CK01_public_qr_never_returns_personal_or_internal_fields; VT (portal) | Đạt |
| CK-02 | Phản ánh, đề nghị (captcha, mã tra cứu), xử lý | `/tra-cuu/gui-phan-anh`, `/feedback` | `/public/feedback`, `/feedback` | IT: Citizen_feedback_with_captcha_tracking_and_handling | Đạt |

## Yêu cầu phi chức năng (§17, §18)

| Mục | Nội dung | Vị trí | Kiểm thử | Trạng thái |
|---|---|---|---|---|
| §17.2 | Triển khai container, CI/CD, rollback | `docker-compose.yml`, `deploy/`, `.github/workflows/ci.yml`, `TRIEN_KHAI.md` | CI job `e2e` dựng toàn stack | Đạt |
| §17.3 | HTTPS/HSTS, header bảo mật, CSRF, rate limit, mã hóa PII, bí mật qua env | `deploy/nginx/`, `Program.cs`, `SecurityGuard.cs` | IT: QT01_*, CK01_* | Đạt |
| §17.4 | Bảo vệ dữ liệu cá nhân (NĐ 13/2023) | `IPiiProtector`, `/houses/{id}/pii` | IT: HS09_*, CK01_*, S18_* | Đạt |
| §17.5 | Sao lưu hằng ngày, giữ 14/8, phục hồi 2 bước, thử nghiệm phục hồi tuần, script CLI | `/admin/backups`, `tools/backup/` | IT: S17_5_backup_two_step_restore_and_restore_test | Đạt |
| §17.6 | Hiệu năng: gom cụm, phân trang server, chỉ mục GIST/trigram/B-tree | `CAU_TRUC_CSDL.md` (chỉ mục) | E2E chạy trên 4.000+ hồ sơ | Đạt |
| §17.7 | Trình duyệt hiện hành, Android 8+, PWA iOS | `mobile/web/manifest.json`, `sw.js` | — | Đạt |
| §17.8 | Tiếng Việt, sáng/tối, responsive | toàn bộ | ảnh `images/hdsd/ld-che-do-toi.png` | Đạt |
| §17.9 | Cấu hình không sửa code; nhiều xã/phường (`CommuneId`) | `/admin/settings`, `/admin/roles`, `/catalogs` | IT | Đạt |
| §18 | API tích hợp LGSP: API key/OAuth2, scope, nhật ký, `NationalAddressDto` | `/admin/api-clients`, `API.md`, `openapi.json`, Postman | IT: S18_integration_api_key_oauth_scopes_and_no_pii | Đạt (DTO cần cập nhật theo đặc tả chính thức 9537/BXD-QLN) |
| §15 | 14 kịch bản trình diễn + đặt lại dữ liệu demo | `e2e/demo/`, `KICH_BAN_TRINH_DIEN.md` | E2E-01..14 (14/14 đạt) | Đạt |

## Kết quả kiểm thử gần nhất (15/12/2026)

| Bộ | Kết quả |
|---|---|
| Unit test (.NET) | 24/24 đạt |
| Integration test (.NET, PostGIS Testcontainers) | 33/33 đạt |
| Playwright §15 (`e2e/demo`) | 14/14 đạt (2,2 phút) |
| Web / portal vitest | 3/3, 1/1 đạt |
| Flutter test | numbering, offline_store, sync, tasks — đạt |

Câu hỏi nghiệp vụ còn mở (thiết kế cấu hình được, giá trị mặc định hợp lý): `CAU_HOI_NGHIEP_VU.md`.
