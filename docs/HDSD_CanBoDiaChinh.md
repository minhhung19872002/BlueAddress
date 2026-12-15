# Hướng dẫn sử dụng — Cán bộ địa chính – xây dựng

Vai trò: **Địa chính – xây dựng** (tài khoản demo `diachinh`): lập, cập nhật hồ sơ số nhà, danh mục, phương án đánh số, cấp biển, hồ sơ hành chính.

## 1. Danh sách hồ sơ (HS-01)
![Danh sách](images/hdsd/dc-danh-sach.png)

- Thẻ KPI phía trên (tổng, đã có số, chưa có số, chờ kiểm tra, cảnh báo…) — bấm để lọc nhanh.
- Ô tìm kiếm: mã hồ sơ, *số nhà + tên đường* (`27 Hùng Vương`), chủ hộ / người đại diện (gõ không dấu được), CCCD, SĐT.
- Bộ lọc: khu phố, tuyến, trạng thái số, giai đoạn duyệt, biển số, nguồn gốc, ngày tạo. Bộ lọc lưu trên đường dẫn — sao chép gửi đồng nghiệp.
- **Chọn cột**, chọn nhiều dòng để thao tác hàng loạt (chuyển kiểm tra, đánh dấu khảo sát lại, in tem QR).
- **Xuất dữ liệu**: Excel (theo bộ lọc, cột đang chọn) hoặc GeoJSON lớp nhà.

## 2. Lập hồ sơ (HS-02, HS-05)
![Lập hồ sơ](images/hdsd/dc-lap-ho-so.png)

1. Đặt vị trí: bấm vào bản đồ bên phải hoặc **Lấy GPS** (hiện sai số); kéo điểm đỏ để chỉnh.
2. Hệ thống tự gợi ý **khu phố** (theo ranh giới) và **tuyến** gần nhất (< 80 m).
3. Nhập **số nhà hiện tại** — kiểm tra ngay trùng số / sai chẵn-lẻ (cảnh báo đỏ kèm **Xem hồ sơ trùng**). Nhà chưa có số: chọn *Trạng thái số = Chưa có số*.
4. **Gợi ý số**: hệ thống đề xuất số (số phụ khi xen giữa hai nhà đã có số) kèm giải thích → **Dùng số này**.
5. Thông tin chủ hộ, người đại diện, CCCD, SĐT (mã hóa khi lưu), địa chỉ cũ; địa chỉ mới để trống để tự sinh.
6. **Lưu** hoặc **Lưu và chuyển kiểm tra**.

## 3. Chi tiết hồ sơ (HS-03..10)
![Chi tiết](images/hdsd/dc-chi-tiet.png)

- **Sửa**: sửa số trong thời hạn khóa (mặc định 48 giờ); quá hạn phải nhập lý do. Hai người cùng sửa → hộp thoại so sánh từng trường để chọn bản giữ lại.
- CCCD/SĐT hiển thị đã che; bấm biểu tượng con mắt (nếu có quyền) để xem đầy đủ — ghi nhật ký.
- Tab **Hình ảnh**: tải ảnh mặt tiền, ảnh biển, ảnh hiện trạng.
- Tab **Lịch sử**: số nhà/địa chỉ, thay đổi từng trường, các bước duyệt, biển số, nhật ký đầy đủ.
- **Duyệt hồ sơ** → *Chuyển kiểm tra*; **Khảo sát lại** (giao lại cho khảo sát kèm lý do); **Xem trên bản đồ**; in **tem QR**, **mẫu biển**.

## 4. Bản đồ số (BD-01..05)
![Bản đồ](images/hdsd/dc-ban-do.png)

- Nhà gom cụm, màu theo trạng thái; lớp tuyến, ranh giới, phân vùng đợt, bản đồ chuyên đề.
- Popup nhà: **Xem hồ sơ**, **Chỉ đường**, **Nhà lân cận**. Chuột phải: lập hồ sơ tại điểm, tìm nhà trong bán kính, chỉ đường đến điểm.
- Bảng bên phải: danh sách nhà trong vùng nhìn, kết quả lân cận, chỉ đường (quãng đường, thời gian).
- **Xuất dữ liệu bản đồ**: GeoJSON / KML.

## 5. Cảnh báo trùng / sai quy tắc (§9)
![Cảnh báo](images/hdsd/dc-canh-bao.png)

Loại: trùng số, sai chẵn/lẻ, sai thứ tự, số phụ không có số chính, nhà xa tuyến. **Kiểm tra ngay** (tự chạy 01:00 và sau khi hồ sơ thay đổi). Xử lý: *Sửa hồ sơ*, *Đang xử lý*, *Đã xử lý*, *Bỏ qua* (không báo lại).

## 6. Phương án đánh số (PA-01..04)
![Phương án](images/hdsd/dc-phuong-an.png)

Tạo phương án cho tuyến/khu vực → thêm nhà (theo phạm vi hoặc khoanh vùng trên bản đồ) → **Sinh số** theo quy tắc → sửa tay từng nhà → **Trình duyệt** → lãnh đạo duyệt: số chính thức, lịch sử và danh sách cấp biển được tạo trong một bước.

## 7. Biển số nhà (BS-01..04)
![Biển số](images/hdsd/dc-bien-so.png)

**Cấp biển** (mới / cấp đổi / cấp lại), theo dõi trạng thái *Đã cấp → Đã gắn / Chưa gắn được*, **Thu hồi**, **Xuất Excel**.

## 8. Nhập dữ liệu (DM-06) và đối soát tên đường (DM-03)
![Nhập dữ liệu](images/hdsd/dc-nhap-du-lieu.png)

1. Tải tệp Excel/CSV/GeoJSON → hệ thống tự nhận dòng tiêu đề và **ghép cột** theo từ đồng nghĩa (sửa tay được, lưu thành mẫu).
2. **Kiểm tra**: lỗi từng dòng, tải tệp lỗi. **Nhập** → lô nhập; **Hoàn tác lô** nếu nhập nhầm.
3. Tên đường không khớp danh mục → **Đối soát tên đường**: gán tuyến, lưu bí danh cho lần sau.

![Đối soát](images/hdsd/dc-doi-soat-ten-duong.png)

## 9. Hồ sơ hành chính (HC-01..03)
![Hồ sơ hành chính](images/hdsd/dc-ho-so-hanh-chinh.png)

Tiếp nhận (in phiếu tiếp nhận, số `HS-YYYY-nnnnnn`, hạn trả theo ngày làm việc) → phân công → thẩm định → khảo sát → duyệt số → cấp biển → trả kết quả. In **Giấy chứng nhận số nhà** (sơ đồ vị trí, QR) và **ký số**; kiểm tra chữ ký trên tệp đã ký.
