# Cấu trúc cơ sở dữ liệu

> Sinh tự động từ CSDL đang chạy bằng `python tools/docs-gen/gen_docs.py` — không sửa tay. PostgreSQL 16 + PostGIS 3.4, tên bảng/cột snake_case (EF Core). Enum lưu dạng chuỗi tiếng Anh, nhãn tiếng Việt ở `/api/v1/meta/enums`.

Tổng số bảng nghiệp vụ: **50**. Bảng có `is_deleted` dùng xóa mềm; `xmin` là cột hệ thống dùng làm khóa lạc quan.

## Sơ đồ quan hệ (ERD)

```mermaid
erDiagram
    houses ||--o{ admin_dossiers : "house_id"
    admin_units ||--o{ admin_units : "parent_id"
    admin_dossiers ||--o{ dossier_steps : "dossier_id"
    houses ||--o{ field_task_houses : "house_id"
    users ||--o{ field_tasks : "assignee_user_id"
    campaigns ||--o{ field_tasks : "campaign_id"
    zones ||--o{ field_tasks : "zone_id"
    houses ||--o{ house_photos : "house_id"
    houses ||--o{ house_plates : "house_id"
    admin_units ||--o{ houses : "hamlet_id"
    record_statuses ||--o{ houses : "status_id"
    streets ||--o{ houses : "street_id"
    houses ||--o{ numbering_plan_items : "house_id"
    numbering_plans ||--o{ numbering_plan_items : "plan_id"
    streets ||--o{ numbering_plans : "street_id"
    roles ||--o{ role_permissions : "role_id"
    streets ||--o{ street_hamlets : "street_id"
    admin_units ||--o{ streets : "admin_unit_id"
    streets ||--o{ streets : "parent_street_id"
    roles ||--o{ user_roles : "role_id"
    users ||--o{ user_roles : "user_id"
    admin_units ||--o{ users : "admin_unit_id"
    departments ||--o{ users : "department_id"
    zones ||--o{ zone_streets : "zone_id"
```

## Danh sách bảng

- [`__ef_migrations`](#__ef_migrations) — Lịch sử migration EF Core
- [`admin_dossiers`](#admin_dossiers) — Hồ sơ hành chính (HC-01..03): số HS-YYYY-nnnnnn, hạn trả
- [`admin_units`](#admin_units) — Đơn vị hành chính: tỉnh, xã/phường, khu phố/ấp (DM-01), ranh giới đa giác
- [`api_call_logs`](#api_call_logs) — Nhật ký gọi API tích hợp
- [`api_clients`](#api_clients) — Hệ thống kết nối API tích hợp LGSP (§18): phạm vi, băm khóa bí mật
- [`audit_logs`](#audit_logs) — Nhật ký hệ thống (QT-07): người, thời điểm, đối tượng, giá trị cũ/mới (PII che)
- [`backup_jobs`](#backup_jobs) — Lịch sử sao lưu / phục hồi / thử nghiệm phục hồi (§17.5)
- [`building_types`](#building_types) — Danh mục loại công trình
- [`campaigns`](#campaigns) — Đợt khảo sát / thi công (KS-01, TC-01)
- [`citizen_feedback`](#citizen_feedback) — Phản ánh, đề nghị của người dân (cổng công khai)
- [`client_telemetry`](#client_telemetry) — Đo lường phía trình duyệt: lỗi JS, thời gian tải bản đồ (QT-10)
- [`counters`](#counters) — Bộ đếm sinh mã (mã hồ sơ, số hồ sơ hành chính)
- [`daily_plans`](#daily_plans) — Kế hoạch theo ngày (KS-05)
- [`departments`](#departments) — Phòng ban
- [`dossier_attachments`](#dossier_attachments) — Tệp đính kèm hồ sơ hành chính, GCN đã ký
- [`dossier_notes`](#dossier_notes) — Ghi chú / ý kiến xử lý
- [`dossier_steps`](#dossier_steps) — Các bước xử lý hồ sơ hành chính
- [`field_task_events`](#field_task_events) — Nhật ký nhiệm vụ: giao, nhận, nộp, nghiệm thu
- [`field_task_houses`](#field_task_houses) — Nhà thuộc nhiệm vụ, kết quả nghiệm thu
- [`field_tasks`](#field_tasks) — Nhiệm vụ hiện trường (KS-02/03, TC-02)
- [`house_address_history`](#house_address_history) — Lịch sử số nhà / địa chỉ (HS-07): cấp mới, cấp đổi, điều chỉnh
- [`house_change_log`](#house_change_log) — Lịch sử thay đổi từng trường hồ sơ (HS-07)
- [`house_location_history`](#house_location_history) — Lịch sử hiệu chỉnh vị trí (HS-06)
- [`house_photos`](#house_photos) — Ảnh hồ sơ (MinIO), ảnh thu nhỏ
- [`house_plate_events`](#house_plate_events) — Vòng đời biển số: cấp, gắn, chưa gắn được, thu hồi
- [`house_plates`](#house_plates) — Biển số nhà (BS-01..04): số biển, hình thức cấp, trạng thái
- [`house_review_events`](#house_review_events) — Các bước duyệt hồ sơ (HS-08): chuyển kiểm tra, trả lại, phê duyệt, ký
- [`houses`](#houses) — Hồ sơ số nhà (HS): số hiện tại, phía, vị trí, chủ hộ (CCCD/SĐT mã hóa), trạng thái, giai đoạn duyệt
- [`idempotency_records`](#idempotency_records) — Khóa Idempotency-Key của app di động (DD-06)
- [`import_batches`](#import_batches) — Lô nhập dữ liệu (DM-06), hoàn tác lô
- [`import_mapping_templates`](#import_mapping_templates) — Mẫu ghép cột khi nhập
- [`notifications`](#notifications) — Thông báo trong hệ thống (TB-01)
- [`numbering_plan_items`](#numbering_plan_items) — Nhà trong phương án: số đề xuất, sửa tay
- [`numbering_plans`](#numbering_plans) — Phương án đánh số (PA-01..04)
- [`permissions`](#permissions) — Danh mục quyền (QT-05)
- [`record_statuses`](#record_statuses) — Danh mục trạng thái hồ sơ (cấu hình được)
- [`refresh_tokens`](#refresh_tokens) — Refresh token (xoay vòng, phát hiện dùng lại) QT-01
- [`reminders`](#reminders) — Nhắc hạn (TB-02), chống trùng 23 giờ
- [`role_permissions`](#role_permissions) — Quyền của vai trò
- [`roles`](#roles) — Vai trò (QT-04)
- [`rule_warnings`](#rule_warnings) — Cảnh báo trùng số / sai quy tắc (§9), fingerprint ổn định
- [`street_hamlets`](#street_hamlets) — Tuyến đi qua khu phố nào (n-n)
- [`street_signs`](#street_signs) — Biển tên đường (DM-05)
- [`streets`](#streets) — Tuyến đường, hẻm (DM-02): hình học, phía số lẻ, cách đánh số, hẻm cha
- [`system_settings`](#system_settings) — Cấu hình hệ thống (QT-08, QT-09)
- [`usage_statuses`](#usage_statuses) — Danh mục hiện trạng sử dụng
- [`user_roles`](#user_roles) — Vai trò của người dùng
- [`users`](#users) — Người dùng (QT-03): phạm vi dữ liệu QT-06, khóa đăng nhập
- [`zone_streets`](#zone_streets) — Tuyến thuộc phân vùng
- [`zones`](#zones) — Phân vùng của đợt (PostGIS)

## __ef_migrations

Lịch sử migration EF Core

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `MigrationId` | character varying(150) |  | PK |  |
| `ProductVersion` | character varying(32) |  |  |  |

Chỉ mục: `PK___ef_migrations` B-tree UNIQUE

## admin_dossiers

Hồ sơ hành chính (HC-01..03): số HS-YYYY-nnnnnn, hạn trả

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `dossier_no` | text |  |  |  |
| `request_type` | character varying(40) |  |  |  |
| `channel` | character varying(40) |  |  |  |
| `commune_id` | uuid |  |  | Xã/phường (đa đơn vị) |
| `applicant_name` | text |  |  |  |
| `applicant_id_number_enc` | text | có |  |  |
| `applicant_phone_enc` | text | có |  |  |
| `applicant_address` | text | có |  |  |
| `content` | text | có |  |  |
| `house_id` | uuid | có | FK → `houses` | Hồ sơ nhà |
| `current_step` | character varying(40) |  |  |  |
| `status` | character varying(40) |  |  |  |
| `received_at` | timestamp with time zone |  |  |  |
| `due_date` | timestamp with time zone |  |  |  |
| `completed_at` | timestamp with time zone | có |  |  |
| `result` | text | có |  |  |
| `reject_reason` | text | có |  |  |
| `tracking_code` | text |  |  |  |
| `certificate_pdf_key` | text | có |  |  |
| `signed_pdf_key` | text | có |  |  |
| `current_assignee_id` | uuid | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |
| `certificate_no` | text | có |  |  |
| `signature_provider` | text | có |  |  |
| `signed_at` | timestamp with time zone | có |  |  |
| `signed_by` | text | có |  |  |
| `survey_task_id` | uuid | có |  |  |

Chỉ mục: `ix_admin_dossiers_dossier_no` B-tree UNIQUE, `ix_admin_dossiers_house_id` B-tree, `ix_admin_dossiers_tracking_code` B-tree UNIQUE

## admin_units

Đơn vị hành chính: tỉnh, xã/phường, khu phố/ấp (DM-01), ranh giới đa giác

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `level` | character varying(40) |  |  |  |
| `parent_id` | uuid | có | FK → `admin_units` |  |
| `boundary` | geometry | có |  | Ranh giới đa giác |
| `population` | integer | có |  |  |
| `household_count` | integer | có |  |  |
| `sort_order` | integer |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_admin_units_boundary` GIST, `ix_admin_units_code` B-tree UNIQUE, `ix_admin_units_parent_id` B-tree

## api_call_logs

Nhật ký gọi API tích hợp

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `at` | timestamp with time zone |  |  |  |
| `api_client_id` | uuid | có |  |  |
| `client_id` | text | có |  |  |
| `method` | text |  |  |  |
| `path` | text |  |  |  |
| `status` | integer |  |  |  |
| `duration_ms` | integer |  |  |  |
| `ip` | text | có |  |  |

Chỉ mục: `ix_api_call_logs_api_client_id_at` B-tree, `ix_api_call_logs_at` B-tree

## api_clients

Hệ thống kết nối API tích hợp LGSP (§18): phạm vi, băm khóa bí mật

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `client_id` | text |  |  |  |
| `name` | text |  |  |  |
| `secret_hash` | text |  |  | SHA-256 khóa bí mật |
| `scopes` | _text |  |  |  |
| `is_active` | boolean |  |  |  |
| `last_used_at` | timestamp with time zone | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_api_clients_client_id` B-tree UNIQUE

## audit_logs

Nhật ký hệ thống (QT-07): người, thời điểm, đối tượng, giá trị cũ/mới (PII che)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `at` | timestamp with time zone |  |  |  |
| `user_id` | uuid | có |  |  |
| `username` | text | có |  |  |
| `ip` | text | có |  |  |
| `user_agent` | text | có |  |  |
| `entity_type` | text |  |  |  |
| `entity_id` | text | có |  |  |
| `action` | text |  |  |  |
| `before_json` | text | có |  |  |
| `after_json` | text | có |  |  |
| `summary` | text | có |  |  |

Chỉ mục: `ix_audit_logs_at` B-tree, `ix_audit_logs_entity_type_entity_id` B-tree

## backup_jobs

Lịch sử sao lưu / phục hồi / thử nghiệm phục hồi (§17.5)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `started_at` | timestamp with time zone |  |  |  |
| `finished_at` | timestamp with time zone | có |  |  |
| `size_bytes` | bigint |  |  |  |
| `status` | text |  |  |  |
| `path` | text | có |  |  |
| `kind` | text |  |  |  |
| `message` | text | có |  |  |
| `last_restore_test_at` | timestamp with time zone | có |  |  |
| `last_restore_test_result` | text | có |  |  |

## building_types

Danh mục loại công trình

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `sort_order` | integer |  |  |  |
| `is_active` | boolean |  |  |  |

## campaigns

Đợt khảo sát / thi công (KS-01, TC-01)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `type` | character varying(40) |  |  |  |
| `name` | text |  |  |  |
| `start_date` | date |  |  |  |
| `end_date` | date |  |  |  |
| `commune_id` | uuid |  |  | Xã/phường (đa đơn vị) |
| `status` | character varying(40) |  |  |  |
| `planned_house_count` | integer |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

## citizen_feedback

Phản ánh, đề nghị của người dân (cổng công khai)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid | có |  | Hồ sơ nhà |
| `commune_id` | uuid | có |  | Xã/phường (đa đơn vị) |
| `qr_token` | text | có |  |  |
| `type` | character varying(40) |  |  |  |
| `content` | text |  |  |  |
| `contact_phone_enc` | text | có |  |  |
| `contact_email` | text | có |  |  |
| `photo_key` | text | có |  |  |
| `status` | character varying(40) |  |  |  |
| `handled_by` | uuid | có |  |  |
| `response` | text | có |  |  |
| `responded_at` | timestamp with time zone | có |  |  |
| `tracking_code` | text |  |  |  |
| `address_text` | text | có |  |  |
| `location` | geometry | có |  | Vị trí điểm (EPSG:4326) |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_citizen_feedback_location` GIST, `ix_citizen_feedback_tracking_code` B-tree UNIQUE

## client_telemetry

Đo lường phía trình duyệt: lỗi JS, thời gian tải bản đồ (QT-10)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `at` | timestamp with time zone |  |  |  |
| `kind` | text |  |  |  |
| `message` | text | có |  |  |
| `value_ms` | double precision | có |  |  |
| `url` | text | có |  |  |
| `user_agent` | text | có |  |  |
| `user_id` | uuid | có |  |  |

Chỉ mục: `ix_client_telemetry_at` B-tree

## counters

Bộ đếm sinh mã (mã hồ sơ, số hồ sơ hành chính)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `key` | text |  | PK |  |
| `value` | bigint |  |  |  |

## daily_plans

Kế hoạch theo ngày (KS-05)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `campaign_id` | uuid |  |  |  |
| `date` | date |  |  |  |
| `user_id` | uuid | có |  |  |
| `hamlet_id` | uuid | có |  | Khu phố |
| `planned_count` | integer |  |  |  |

## departments

Phòng ban

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `name` | text |  |  |  |
| `admin_unit_id` | uuid | có |  |  |
| `parent_id` | uuid | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

## dossier_attachments

Tệp đính kèm hồ sơ hành chính, GCN đã ký

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `dossier_id` | uuid |  |  |  |
| `step_id` | uuid | có |  |  |
| `file_name` | text |  |  |  |
| `object_key` | text |  |  |  |
| `doc_type` | text |  |  |  |
| `uploaded_by` | uuid | có |  |  |
| `uploaded_at` | timestamp with time zone |  |  |  |
| `size` | bigint |  |  |  |

## dossier_notes

Ghi chú / ý kiến xử lý

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `dossier_id` | uuid |  |  |  |
| `content` | text |  |  |  |
| `by_user_id` | uuid | có |  |  |
| `by_user_name` | text | có |  |  |
| `at` | timestamp with time zone |  |  |  |

## dossier_steps

Các bước xử lý hồ sơ hành chính

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `dossier_id` | uuid |  | FK → `admin_dossiers` |  |
| `step` | character varying(40) |  |  |  |
| `assignee_user_id` | uuid | có |  |  |
| `assignee_name` | text | có |  |  |
| `started_at` | timestamp with time zone |  |  |  |
| `due_at` | timestamp with time zone |  |  |  |
| `completed_at` | timestamp with time zone | có |  |  |
| `note` | text | có |  |  |
| `is_overdue` | boolean |  |  |  |

Chỉ mục: `ix_dossier_steps_dossier_id` B-tree

## field_task_events

Nhật ký nhiệm vụ: giao, nhận, nộp, nghiệm thu

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `task_id` | uuid |  |  |  |
| `event_type` | text |  |  |  |
| `message` | text |  |  |  |
| `by_user_id` | uuid | có |  |  |
| `by_user_name` | text | có |  |  |
| `at` | timestamp with time zone |  |  |  |

Chỉ mục: `ix_field_task_events_task_id` B-tree

## field_task_houses

Nhà thuộc nhiệm vụ, kết quả nghiệm thu

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `task_id` | uuid |  | PK |  |
| `house_id` | uuid |  | PK | Hồ sơ nhà |
| `result` | character varying(40) |  |  |  |
| `review_note` | text | có |  |  |
| `added_at` | timestamp with time zone |  |  |  |
| `reviewed_at` | timestamp with time zone | có |  |  |

Chỉ mục: `ix_field_task_houses_house_id` B-tree

## field_tasks

Nhiệm vụ hiện trường (KS-02/03, TC-02)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `campaign_id` | uuid |  | FK → `campaigns` |  |
| `zone_id` | uuid | có | FK → `zones` |  |
| `assignee_user_id` | uuid |  | FK → `users` |  |
| `quota_houses` | integer |  |  |  |
| `due_date` | date | có |  |  |
| `notes` | text | có |  |  |
| `status` | character varying(40) |  |  |  |
| `started_at` | timestamp with time zone | có |  |  |
| `submitted_at` | timestamp with time zone | có |  |  |
| `completed_at` | timestamp with time zone | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_field_tasks_assignee_user_id` B-tree, `ix_field_tasks_campaign_id` B-tree, `ix_field_tasks_zone_id` B-tree

## house_address_history

Lịch sử số nhà / địa chỉ (HS-07): cấp mới, cấp đổi, điều chỉnh

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  |  | Hồ sơ nhà |
| `old_number` | text | có |  |  |
| `new_number` | text | có |  |  |
| `old_address` | text | có |  |  |
| `new_address` | text | có |  |  |
| `change_type` | character varying(40) |  |  |  |
| `reason` | text | có |  |  |
| `decision_no` | text | có |  |  |
| `effective_date` | date | có |  |  |
| `changed_by` | uuid | có |  |  |
| `changed_by_name` | text | có |  |  |
| `changed_at` | timestamp with time zone |  |  |  |

Chỉ mục: `ix_house_address_history_house_id` B-tree

## house_change_log

Lịch sử thay đổi từng trường hồ sơ (HS-07)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  |  | Hồ sơ nhà |
| `field` | text |  |  |  |
| `old_value` | text | có |  |  |
| `new_value` | text | có |  |  |
| `changed_by` | uuid | có |  |  |
| `changed_by_name` | text | có |  |  |
| `changed_at` | timestamp with time zone |  |  |  |

Chỉ mục: `ix_house_change_log_house_id` B-tree

## house_location_history

Lịch sử hiệu chỉnh vị trí (HS-06)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  |  | Hồ sơ nhà |
| `old_location` | geometry | có |  |  |
| `new_location` | geometry | có |  |  |
| `changed_by` | uuid | có |  |  |
| `changed_at` | timestamp with time zone |  |  |  |

Chỉ mục: `ix_house_location_history_house_id` B-tree, `ix_house_location_history_new_location` GIST, `ix_house_location_history_old_location` GIST

## house_photos

Ảnh hồ sơ (MinIO), ảnh thu nhỏ

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  | FK → `houses` | Hồ sơ nhà |
| `photo_type` | character varying(40) |  |  |  |
| `object_key` | text |  |  |  |
| `thumbnail_key` | text | có |  |  |
| `taken_at` | timestamp with time zone | có |  |  |
| `location` | geometry | có |  | Vị trí điểm (EPSG:4326) |
| `uploaded_by` | uuid | có |  |  |
| `uploaded_at` | timestamp with time zone |  |  |  |
| `width` | integer |  |  |  |
| `height` | integer |  |  |  |
| `is_deleted` | boolean |  |  | Đã xóa mềm |

Chỉ mục: `ix_house_photos_house_id` B-tree, `ix_house_photos_location` GIST

## house_plate_events

Vòng đời biển số: cấp, gắn, chưa gắn được, thu hồi

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `plate_id` | uuid |  |  |  |
| `from_status` | character varying(40) | có |  |  |
| `to_status` | character varying(40) |  |  |  |
| `note` | text | có |  |  |
| `by_user_id` | uuid | có |  |  |
| `by_user_name` | text | có |  |  |
| `at` | timestamp with time zone |  |  |  |

Chỉ mục: `ix_house_plate_events_plate_id` B-tree

## house_plates

Biển số nhà (BS-01..04): số biển, hình thức cấp, trạng thái

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  | FK → `houses` | Hồ sơ nhà |
| `plate_number` | text |  |  |  |
| `issue_type` | character varying(40) |  |  |  |
| `status` | character varying(40) |  |  |  |
| `issued_at` | timestamp with time zone |  |  |  |
| `installed_at` | timestamp with time zone | có |  |  |
| `installed_by` | uuid | có |  |  |
| `not_installed_reason` | text | có |  |  |
| `revoked_at` | timestamp with time zone | có |  |  |
| `revoke_reason` | text | có |  |  |
| `photo_ids` | _uuid |  |  |  |
| `location` | geometry | có |  | Vị trí điểm (EPSG:4326) |
| `install_task_id` | uuid | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_house_plates_house_id` B-tree, `ix_house_plates_location` GIST

## house_review_events

Các bước duyệt hồ sơ (HS-08): chuyển kiểm tra, trả lại, phê duyệt, ký

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_id` | uuid |  |  | Hồ sơ nhà |
| `from_stage` | character varying(40) |  |  |  |
| `to_stage` | character varying(40) |  |  |  |
| `action` | text |  |  |  |
| `by_user_id` | uuid | có |  |  |
| `by_user_name` | text | có |  |  |
| `at` | timestamp with time zone |  |  |  |
| `reason` | text | có |  |  |

Chỉ mục: `ix_house_review_events_house_id` B-tree

## houses

Hồ sơ số nhà (HS): số hiện tại, phía, vị trí, chủ hộ (CCCD/SĐT mã hóa), trạng thái, giai đoạn duyệt

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `house_code` | text |  |  | Mã định danh hồ sơ |
| `qr_token` | text |  |  |  |
| `commune_id` | uuid |  |  | Xã/phường (đa đơn vị) |
| `hamlet_id` | uuid | có | FK → `admin_units` | Khu phố |
| `street_id` | uuid | có | FK → `streets` | Tuyến đường |
| `parent_street_id` | uuid | có |  |  |
| `current_number` | text | có |  | Số nhà hiện tại |
| `main_number` | integer | có |  |  |
| `sub_suffix` | text | có |  |  |
| `number_type` | character varying(40) |  |  |  |
| `position_type` | character varying(40) |  |  |  |
| `side` | character varying(40) | có |  |  |
| `number_status` | character varying(40) |  |  | Trạng thái số |
| `old_address` | text | có |  |  |
| `new_address` | text | có |  |  |
| `standardized_address_json` | text | có |  |  |
| `raw_street_name` | text | có |  |  |
| `owner_name` | text | có |  |  |
| `owner_name_unaccent` | text | có |  |  |
| `owner_id_number_enc` | text | có |  | CCCD chủ hộ (AES-256-GCM) |
| `owner_id_number_hash` | text | có |  | HMAC CCCD để tìm chính xác |
| `owner_phone_enc` | text | có |  | SĐT (AES-256-GCM) |
| `owner_phone_hash` | text | có |  | HMAC SĐT |
| `representative_name` | text | có |  |  |
| `household_count` | integer | có |  |  |
| `building_type_id` | uuid | có |  |  |
| `floors` | integer | có |  |  |
| `land_area_m2` | double precision | có |  |  |
| `floor_area_m2` | double precision | có |  |  |
| `usage_status_id` | uuid | có |  |  |
| `needs_plate` | boolean |  |  |  |
| `notes` | text | có |  |  |
| `location` | geometry | có |  | Vị trí điểm (EPSG:4326) |
| `location_accuracy_m` | double precision | có |  |  |
| `location_source` | character varying(40) | có |  |  |
| `chainage_m` | double precision | có |  | Lý trình dọc tuyến (m) |
| `computed_side` | character varying(40) | có |  | Phía tính theo hình học |
| `distance_to_street_m` | double precision | có |  |  |
| `review_stage` | character varying(40) |  |  | Giai đoạn duyệt |
| `status_id` | uuid | có | FK → `record_statuses` |  |
| `needs_resurvey` | boolean |  |  |  |
| `resurvey_reason` | text | có |  |  |
| `resurvey_marked_by` | uuid | có |  |  |
| `resurvey_marked_at` | timestamp with time zone | có |  |  |
| `has_rule_warning` | boolean |  |  |  |
| `source` | character varying(40) |  |  |  |
| `import_batch_id` | uuid | có |  |  |
| `number_editable_until` | timestamp with time zone |  |  |  |
| `plate_status` | character varying(40) | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |
| `number_needs_reconfirm` | boolean |  |  |  |
| `submitted_at` | timestamp with time zone | có |  |  |
| `submitted_by` | uuid | có |  |  |

Chỉ mục: `ix_houses_commune_id_hamlet_id` B-tree, `ix_houses_hamlet_id` B-tree, `ix_houses_house_code` B-tree UNIQUE, `ix_houses_location` GIST, `ix_houses_number_status` B-tree, `ix_houses_owner_id_number_hash` B-tree, `ix_houses_owner_name_unaccent` GIN (trigram), `ix_houses_owner_phone_hash` B-tree, `ix_houses_qr_token` B-tree UNIQUE, `ix_houses_review_stage` B-tree, `ix_houses_status_id` B-tree, `ix_houses_street_id_current_number` B-tree, `ix_houses_updated_at` B-tree

## idempotency_records

Khóa Idempotency-Key của app di động (DD-06)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `key` | text |  | PK |  |
| `operation` | text |  |  |  |
| `status_code` | integer |  |  |  |
| `response_json` | text | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |

## import_batches

Lô nhập dữ liệu (DM-06), hoàn tác lô

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `kind` | text |  |  |  |
| `file_name` | text |  |  |  |
| `imported_by` | uuid | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `total_rows` | integer |  |  |  |
| `imported_rows` | integer |  |  |  |
| `error_rows` | integer |  |  |  |
| `error_file_key` | text | có |  |  |
| `status` | text |  |  |  |
| `undone_at` | timestamp with time zone | có |  |  |
| `columns_json` | text | có |  |  |
| `imported_at` | timestamp with time zone | có |  |  |
| `imported_by_name` | text | có |  |  |
| `mapping_json` | text | có |  |  |
| `options_json` | text | có |  |  |
| `rows_key` | text | có |  |  |
| `sheet_name` | text | có |  |  |
| `skipped_rows` | integer |  |  |  |
| `undo_reason` | text | có |  |  |
| `undone_by` | uuid | có |  |  |
| `warning_rows` | integer |  |  |  |

## import_mapping_templates

Mẫu ghép cột khi nhập

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `name` | text |  |  |  |
| `kind` | text |  |  |  |
| `mapping_json` | text |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |

## notifications

Thông báo trong hệ thống (TB-01)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `user_id` | uuid |  |  |  |
| `title` | text |  |  |  |
| `body` | text | có |  |  |
| `link` | text | có |  |  |
| `is_read` | boolean |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `type` | text |  |  |  |

Chỉ mục: `ix_notifications_user_id_is_read` B-tree

## numbering_plan_items

Nhà trong phương án: số đề xuất, sửa tay

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `plan_id` | uuid |  | FK → `numbering_plans` |  |
| `house_id` | uuid |  | FK → `houses` | Hồ sơ nhà |
| `side` | character varying(40) | có |  |  |
| `order_index` | integer |  |  |  |
| `old_number` | text | có |  |  |
| `proposed_number` | text | có |  |  |
| `validation_errors_json` | text | có |  |  |
| `is_manual_override` | boolean |  |  |  |

Chỉ mục: `ix_numbering_plan_items_house_id` B-tree, `ix_numbering_plan_items_plan_id_house_id` B-tree UNIQUE

## numbering_plans

Phương án đánh số (PA-01..04)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `street_id` | uuid |  | FK → `streets` | Tuyến đường |
| `commune_id` | uuid |  |  | Xã/phường (đa đơn vị) |
| `scope` | character varying(40) |  |  |  |
| `from_chainage_m` | double precision | có |  |  |
| `to_chainage_m` | double precision | có |  |  |
| `split_odd_even` | boolean |  |  |  |
| `odd_side` | character varying(40) |  |  |  |
| `start_number` | integer |  |  |  |
| `step` | integer |  |  |  |
| `method` | character varying(40) |  |  |  |
| `distance_unit_m` | double precision |  |  |  |
| `status` | character varying(40) |  |  |  |
| `submitted_by` | uuid | có |  |  |
| `submitted_at` | timestamp with time zone | có |  |  |
| `approved_by` | uuid | có |  |  |
| `approved_at` | timestamp with time zone | có |  |  |
| `reject_reason` | text | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_numbering_plans_street_id` B-tree

## permissions

Danh mục quyền (QT-05)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `code` | text |  | PK |  |
| `name` | text |  |  |  |
| `group` | text |  |  |  |
| `sort_order` | integer |  |  |  |

## record_statuses

Danh mục trạng thái hồ sơ (cấu hình được)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `color_hex` | text |  |  |  |
| `group` | character varying(40) |  |  |  |
| `is_final` | boolean |  |  |  |
| `sort_order` | integer |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

## refresh_tokens

Refresh token (xoay vòng, phát hiện dùng lại) QT-01

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `user_id` | uuid |  |  |  |
| `token_hash` | text |  |  |  |
| `family_id` | uuid |  |  |  |
| `expires_at` | timestamp with time zone |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by_ip` | text | có |  |  |
| `revoked_at` | timestamp with time zone | có |  |  |
| `revoked_reason` | text | có |  |  |
| `replaced_by_token_id` | uuid | có |  |  |
| `device_info` | text | có |  |  |

Chỉ mục: `ix_refresh_tokens_family_id` B-tree, `ix_refresh_tokens_token_hash` B-tree UNIQUE

## reminders

Nhắc hạn (TB-02), chống trùng 23 giờ

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `user_id` | uuid |  |  |  |
| `created_by` | uuid | có |  | Người tạo |
| `content` | text |  |  |  |
| `due_at` | timestamp with time zone |  |  |  |
| `is_done` | boolean |  |  |  |
| `notified` | boolean |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |

## role_permissions

Quyền của vai trò

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `role_id` | uuid |  | PK |  |
| `permission_code` | text |  | PK |  |

## roles

Vai trò (QT-04)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `description` | text | có |  |  |
| `is_system` | boolean |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_roles_code` B-tree UNIQUE

## rule_warnings

Cảnh báo trùng số / sai quy tắc (§9), fingerprint ổn định

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `type` | character varying(40) |  |  |  |
| `house_id` | uuid |  |  | Hồ sơ nhà |
| `related_house_id` | uuid | có |  |  |
| `street_id` | uuid | có |  | Tuyến đường |
| `commune_id` | uuid |  |  | Xã/phường (đa đơn vị) |
| `message` | text |  |  |  |
| `status` | character varying(40) |  |  |  |
| `handle_note` | text | có |  |  |
| `handled_by` | uuid | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `handled_at` | timestamp with time zone | có |  |  |
| `fingerprint` | text |  |  |  |

Chỉ mục: `ix_rule_warnings_commune_id_status` B-tree, `ix_rule_warnings_fingerprint` B-tree UNIQUE

## street_hamlets

Tuyến đi qua khu phố nào (n-n)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `street_id` | uuid |  | PK | Tuyến đường |
| `hamlet_id` | uuid |  | PK | Khu phố |

## street_signs

Biển tên đường (DM-05)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `street_id` | uuid |  |  | Tuyến đường |
| `location` | geometry | có |  | Vị trí điểm (EPSG:4326) |
| `status` | character varying(40) |  |  |  |
| `photo_ids` | _uuid |  |  |  |
| `installed_at` | timestamp with time zone | có |  |  |
| `notes` | text | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_street_signs_location` GIST

## streets

Tuyến đường, hẻm (DM-02): hình học, phía số lẻ, cách đánh số, hẻm cha

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `type` | character varying(40) |  |  |  |
| `parent_street_id` | uuid | có | FK → `streets` |  |
| `admin_unit_id` | uuid |  | FK → `admin_units` |  |
| `start_point_name` | text | có |  |  |
| `end_point_name` | text | có |  |  |
| `geometry` | geometry | có |  |  |
| `length_m` | double precision | có |  |  |
| `numbering_direction` | text | có |  |  |
| `odd_side` | character varying(40) |  |  |  |
| `numbering_method` | character varying(40) |  |  |  |
| `distance_unit_m` | double precision |  |  |  |
| `width_m` | double precision | có |  |  |
| `aliases` | _text |  |  |  |
| `status` | text |  |  |  |
| `osm_id` | text | có |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_streets_admin_unit_id_code` B-tree UNIQUE, `ix_streets_geometry` GIST, `ix_streets_name` GIN (trigram), `ix_streets_parent_street_id` B-tree

## system_settings

Cấu hình hệ thống (QT-08, QT-09)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `key` | text |  | PK |  |
| `value_json` | jsonb |  |  |  |
| `updated_at` | timestamp with time zone |  |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |

## usage_statuses

Danh mục hiện trạng sử dụng

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |
| `code` | text |  |  |  |
| `name` | text |  |  |  |
| `sort_order` | integer |  |  |  |
| `is_active` | boolean |  |  |  |

## user_roles

Vai trò của người dùng

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `user_id` | uuid |  | PK |  |
| `role_id` | uuid |  | PK |  |

Chỉ mục: `ix_user_roles_role_id` B-tree

## users

Người dùng (QT-03): phạm vi dữ liệu QT-06, khóa đăng nhập

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `username` | text |  |  |  |
| `password_hash` | text |  |  |  |
| `full_name` | text |  |  |  |
| `email` | text | có |  |  |
| `phone` | text | có |  |  |
| `department_id` | uuid | có | FK → `departments` |  |
| `account_level` | character varying(40) |  |  |  |
| `admin_unit_id` | uuid | có | FK → `admin_units` |  |
| `is_locked` | boolean |  |  |  |
| `lock_reason` | text | có |  |  |
| `failed_login_count` | integer |  |  |  |
| `lockout_end` | timestamp with time zone | có |  |  |
| `must_change_password` | boolean |  |  |  |
| `last_login_at` | timestamp with time zone | có |  |  |
| `avatar_url` | text | có |  |  |
| `password_history` | _text |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_users_admin_unit_id` B-tree, `ix_users_department_id` B-tree, `ix_users_username` B-tree UNIQUE

## zone_streets

Tuyến thuộc phân vùng

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `zone_id` | uuid |  | PK |  |
| `street_id` | uuid |  | PK | Tuyến đường |

## zones

Phân vùng của đợt (PostGIS)

| Cột | Kiểu | Null | Khóa | Mô tả |
|---|---|---|---|---|
| `id` | uuid |  | PK | Khóa chính (UUIDv7) |
| `campaign_id` | uuid |  |  |  |
| `name` | text |  |  |  |
| `geometry` | geometry | có |  |  |
| `color` | text |  |  |  |
| `created_at` | timestamp with time zone |  |  | Thời điểm tạo (UTC) |
| `created_by` | uuid | có |  | Người tạo |
| `updated_at` | timestamp with time zone | có |  | Thời điểm sửa |
| `updated_by` | uuid | có |  | Người sửa |
| `is_deleted` | boolean |  |  | Đã xóa mềm |
| `deleted_at` | timestamp with time zone | có |  | Thời điểm xóa |
| `deleted_by` | uuid | có |  | Người xóa |

Chỉ mục: `ix_zones_geometry` GIST
