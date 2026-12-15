# Câu hỏi nghiệp vụ cần xác nhận

Những điểm SPEC chưa quy định rõ. Hệ thống đã chọn phương án mặc định **có thể cấu hình** để không chặn tiến độ;
cần UBND Phường Tân An / Sở Xây dựng xác nhận.

| # | Mã CN | Câu hỏi | Mặc định hiện tại | Cấu hình ở đâu |
|---|-------|---------|-------------------|----------------|
| 1 | HS-03 | Thời hạn được sửa số nhà sau khi lập hồ sơ? | 48 giờ; sau đó chỉ người có quyền `house.edit_number_after_lock` sửa, bắt buộc lý do | Cấu hình hệ thống → Quy tắc đánh số |
| 2 | §9 | Số phụ viết dạng `13A` hay `13/1`? | `13A, 13B…` | Cấu hình → Kiểu số phụ |
| 3 | DM-02 | Số lẻ nằm bên trái hay phải theo hướng đánh số? | Bên trái (TT 08/2024/TT-BXD), đặt riêng từng tuyến | Danh mục → Đường, hẻm |
| 4 | HS-08 | Kích thước biển số nhà, tem QR chính thức? | Biển 300×200 mm nền xanh chữ trắng; tem 50×30 mm | Tham số khi in; cấu hình tem QR |
| 5 | HS-07 | Có cần bước "Ký duyệt" sau "Phê duyệt" cho mọi hồ sơ? | Có (4 giai đoạn), có thể bỏ qua bằng phân quyền | Vai trò & phân quyền |
| 6 | HS-04 | Ảnh bắt buộc gồm những loại nào? | Ảnh mặt tiền | Cấu hình → Ảnh bắt buộc |
| 7 | BD-01 | Nền bản đồ chính thức (VietMap/Google cần khóa thương mại)? | OSM; dự phòng Esri World Street Map; vệ tinh Esri | Cấu hình → Bản đồ |
| 8 | DM-03 | Dữ liệu tuyến dùng nguồn nào (OSM, bản đồ địa chính, số hóa thủ công)? | Dữ liệu mẫu mô phỏng + công cụ nhập OSM | `tools/osm-streets-import` |
| 9 | HS-02 | Khoảng cách tối đa từ nhà tới tim đường trước khi cảnh báo? | 100 m | Cấu hình → Ngưỡng xa tuyến |
| 10 | QT-06 | Cán bộ khu phố có được lập hồ sơ cho nhà ở khu phố khác khi được giao nhiệm vụ? | Có, nếu hồ sơ gắn với nhiệm vụ được giao | (logic, theo nhiệm vụ) |
| 11 | TC-01 | Nhiệm vụ gắn biển lấy những biển nào trong phân vùng? | Biển "Đã cấp" và "Chưa gắn được", chưa thuộc nhiệm vụ thi công khác đang mở | (logic, `FieldService.CreateTaskAsync`) |
| 12 | TC-02 | Tiến độ nhiệm vụ gắn biển tính thế nào? | Biển được xác nhận (đã gắn / chưa gắn được) sau khi nhà vào nhiệm vụ; kết quả "chưa gắn được" từ đợt trước không tính | (logic) |
| 13 | BS-02 | Xác nhận "Đã gắn" có bắt buộc ảnh hiện trường? | Không chặn; nghiệm thu báo "Thiếu ảnh hiện trường gắn biển" | (cảnh báo kiểm soát chất lượng KS-04) |
| 14 | KS-05 | Kế hoạch ngày tính theo ngày làm việc nào? | Nút "Chia đều" bỏ Chủ nhật; có thể sửa tay từng ngày, theo khu phố / cán bộ | Đợt → Kế hoạch theo ngày |
| 15 | HC-01 | Ngày hẹn trả tính ngày nghỉ lễ thế nào? | Chỉ bỏ Thứ Bảy, Chủ nhật; chưa có danh mục ngày lễ — cần bổ sung danh mục nghỉ lễ theo quyết định hằng năm | `HcDueWorkingDays`, `DossierService.AddWorkingDays` |
| 16 | HC-05 | Mẫu Giấy chứng nhận số nhà theo mẫu nào? | Bố cục theo TT 08/2024/TT-BXD; căn cứ pháp lý, cơ quan cấp, hậu tố số GCN là tham số | `CertLegalBasis`, `CertIssuer`, `CertNumberSuffix` |
| 17 | HC-05 | Ký số dùng dịch vụ nào (VNPT SmartCA, Viettel MySign, USB token)? | Bản demo dùng chứng thư tự tạo; có bộ chuyển đổi ký từ xa `POST {Url}/sign-hash` → CMS, và tải lên bản PDF đã ký bằng phần mềm ký ngoài | `SignatureProvider`, `Signing:Remote:*` |
| 18 | CK-02 | Phản ánh công khai có cần đăng nhập/OTP? | Không; chống spam bằng mã kiểm tra + honeypot + giới hạn 10 lần/giờ/IP; SĐT/email chỉ để báo kết quả, được mã hóa | Rate limit `public-submit` |
