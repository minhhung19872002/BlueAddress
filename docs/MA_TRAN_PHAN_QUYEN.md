# Ma trận phân quyền

> Sinh tự động từ dữ liệu seed (`roles`, `permissions`, `role_permissions`) bằng `python tools/docs-gen/gen_docs.py`. Vai trò và quyền cấu hình được tại **Quản trị → Vai trò & phân quyền** (QT-04, QT-05); phạm vi dữ liệu theo người dùng (QT-06).

## Vai trò

| Mã | Tên vai trò | Tài khoản demo |
|---|---|---|
| `cadastral` | Cán bộ địa chính | diachinh |
| `surveyor` | Cán bộ khảo sát | khaosat01, khaosat02, kp1_canbo |
| `checker` | Cán bộ kiểm tra | kiemtra |
| `installer` | Cán bộ thi công | thicong01 |
| `leader` | Lãnh đạo | lanhdao |
| `admin` | Quản trị viên | admin |

## Ma trận

| Nhóm | Quyền | Mã | Cán bộ địa chính | Cán bộ khảo sát | Cán bộ kiểm tra | Cán bộ thi công | Lãnh đạo | Quản trị viên |
|---|---|---|:-:|:-:|:-:|:-:|:-:|:-:|
| Báo cáo | Xem báo cáo | `report.view` | ✔ |  | ✔ |  | ✔ | ✔ |
| Báo cáo | Xuất báo cáo | `report.export` | ✔ |  |  |  | ✔ | ✔ |
| Báo cáo | Xem bảng điều khiển | `dashboard.view` | ✔ |  | ✔ |  | ✔ | ✔ |
| Biển số | Xem biển số | `plate.view` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| Biển số | Cấp biển số | `plate.issue` | ✔ |  |  |  |  | ✔ |
| Biển số | Xác nhận gắn biển | `plate.confirm_install` | ✔ |  |  | ✔ |  | ✔ |
| Biển số | Thu hồi biển | `plate.revoke` | ✔ |  |  |  |  | ✔ |
| Danh mục | Quản lý đơn vị hành chính | `catalog.adminunits.manage` | ✔ |  |  |  |  | ✔ |
| Danh mục | Xem tuyến đường | `catalog.streets.view` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| Danh mục | Quản lý tuyến đường | `catalog.streets.manage` | ✔ |  |  |  |  | ✔ |
| Danh mục | Số hóa hình học tuyến | `catalog.streets.edit_geometry` | ✔ |  |  |  |  | ✔ |
| Danh mục | Quản lý danh mục dùng chung | `catalog.lists.manage` | ✔ |  |  |  |  | ✔ |
| Danh mục | Nhập dữ liệu | `catalog.import` | ✔ |  |  |  |  | ✔ |
| Hệ thống | Xem người dùng | `system.users.view` | ✔ |  |  |  | ✔ | ✔ |
| Hệ thống | Quản lý người dùng | `system.users.manage` |  |  |  |  |  | ✔ |
| Hệ thống | Quản lý vai trò, phân quyền | `system.roles.manage` |  |  |  |  |  | ✔ |
| Hệ thống | Quản lý phòng ban | `system.departments.manage` |  |  |  |  |  | ✔ |
| Hệ thống | Cấu hình hệ thống | `system.settings.manage` |  |  |  |  |  | ✔ |
| Hệ thống | Xem nhật ký hệ thống | `system.audit.view` |  |  |  |  | ✔ | ✔ |
| Hệ thống | Sao lưu, phục hồi | `system.backup.manage` |  |  |  |  |  | ✔ |
| Hệ thống | Giám sát hệ thống | `system.monitor.view` |  |  |  |  | ✔ | ✔ |
| Hệ thống | Quản lý khóa API tích hợp | `system.api_clients.manage` |  |  |  |  |  | ✔ |
| Hồ sơ hành chính | Tiếp nhận hồ sơ | `dossier.receive` | ✔ |  |  |  |  | ✔ |
| Hồ sơ hành chính | Phân công xử lý | `dossier.assign` | ✔ |  |  |  | ✔ | ✔ |
| Hồ sơ hành chính | Xử lý hồ sơ | `dossier.process` | ✔ |  | ✔ |  |  | ✔ |
| Hồ sơ hành chính | Duyệt hồ sơ | `dossier.approve` |  |  |  |  | ✔ | ✔ |
| Hồ sơ hành chính | Ký giấy chứng nhận | `dossier.sign` |  |  |  |  | ✔ | ✔ |
| Hồ sơ hành chính | Mở lại hồ sơ | `dossier.reopen` |  |  |  |  | ✔ | ✔ |
| Hồ sơ số nhà | Xem hồ sơ số nhà | `house.view` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| Hồ sơ số nhà | Tạo hồ sơ | `house.create` | ✔ | ✔ |  |  |  | ✔ |
| Hồ sơ số nhà | Cập nhật hồ sơ | `house.update` | ✔ | ✔ |  |  |  | ✔ |
| Hồ sơ số nhà | Xóa hồ sơ | `house.delete` | ✔ |  |  |  |  | ✔ |
| Hồ sơ số nhà | Sửa số nhà sau thời hạn khóa | `house.edit_number_after_lock` |  |  |  |  |  | ✔ |
| Hồ sơ số nhà | Xem CCCD/SĐT đầy đủ | `house.view_pii` | ✔ |  |  |  | ✔ | ✔ |
| Hồ sơ số nhà | Thêm ảnh | `house.photo.add` | ✔ | ✔ |  | ✔ |  | ✔ |
| Hồ sơ số nhà | Xóa ảnh | `house.photo.delete` | ✔ |  |  |  |  | ✔ |
| Hồ sơ số nhà | Hiệu chỉnh vị trí | `house.location.edit` | ✔ | ✔ |  |  |  | ✔ |
| Hồ sơ số nhà | Xuất dữ liệu hồ sơ | `house.export` | ✔ |  | ✔ |  | ✔ | ✔ |
| Hồ sơ số nhà | In tem QR | `house.qr.print` | ✔ |  |  |  |  | ✔ |
| Hồ sơ số nhà | Đánh dấu khảo sát lại | `house.mark_resurvey` | ✔ |  | ✔ |  | ✔ | ✔ |
| Hồ sơ số nhà | Kiểm tra hồ sơ | `house.review.check` | ✔ |  | ✔ |  | ✔ | ✔ |
| Hồ sơ số nhà | Phê duyệt hồ sơ | `house.review.approve` |  |  |  |  | ✔ | ✔ |
| Hồ sơ số nhà | Ký duyệt hồ sơ | `house.review.sign` |  |  |  |  | ✔ | ✔ |
| Hồ sơ số nhà | Từ chối / trả lại hồ sơ | `house.review.reject` | ✔ |  | ✔ |  | ✔ | ✔ |
| Khảo sát / thi công | Quản lý đợt khảo sát | `survey.campaign.manage` | ✔ |  |  |  |  | ✔ |
| Khảo sát / thi công | Giao nhiệm vụ | `survey.task.assign` | ✔ |  |  |  |  | ✔ |
| Khảo sát / thi công | Thực hiện khảo sát | `survey.task.execute` |  | ✔ |  |  |  | ✔ |
| Khảo sát / thi công | Nghiệm thu khảo sát | `survey.accept` | ✔ |  | ✔ |  | ✔ | ✔ |
| Khảo sát / thi công | Quản lý đợt thi công | `install.campaign.manage` | ✔ |  |  |  |  | ✔ |
| Khảo sát / thi công | Thực hiện gắn biển | `install.task.execute` |  |  |  | ✔ |  | ✔ |
| Khảo sát / thi công | Nghiệm thu thi công | `install.accept` | ✔ |  | ✔ |  | ✔ | ✔ |
| Phản ánh | Xử lý phản ánh người dân | `feedback.handle` | ✔ |  |  |  |  | ✔ |
| Phương án đánh số | Xem phương án | `plan.view` | ✔ |  | ✔ |  | ✔ | ✔ |
| Phương án đánh số | Lập phương án | `plan.manage` | ✔ |  |  |  |  | ✔ |
| Phương án đánh số | Trình duyệt phương án | `plan.submit` | ✔ |  |  |  |  | ✔ |
| Phương án đánh số | Phê duyệt phương án | `plan.approve` |  |  |  |  | ✔ | ✔ |
