# Kịch bản trình diễn (SPEC §15)

Tổng thời gian **≈ 70 phút** cho 14 tình huống, chừa 15 phút cho câu hỏi và thao tác ngẫu nhiên của tổ chuyên gia.
Mỗi tình huống có test tự động tương ứng trong `e2e/demo/NN-*.spec.ts` (chạy `cd e2e && npx playwright test --project=demo`).

## Chuẩn bị (trước giờ trình diễn 30 phút)

| Việc | Cách làm |
|---|---|
| Máy chủ | `ASPNETCORE_ENVIRONMENT=Demo`, `SEED_DEMO=true`; **Giám sát hệ thống**: tất cả "Hoạt động tốt" |
| Đặt lại dữ liệu | Đăng nhập `admin` → nút **Đặt lại dữ liệu demo** trên thanh tiêu đề (< 30 giây) |
| Trình duyệt | Chrome, 2 cửa sổ: (A) cán bộ xử lý, (B) ẩn danh cho vai trò thứ hai. Phóng to 110% cho máy chiếu |
| Điện thoại | Android cài APK flavor TANAN (hoặc iPhone mở `/app/` đã "Thêm vào MH chính"); đăng nhập `khaosat01`; đã tải trước bản đồ khu được giao (tab **Bản đồ** → **Tải bản đồ ngoại tuyến**; quản lý ở **Tài khoản → Bản đồ ngoại tuyến**) |
| Tài khoản | `docs/TAI_KHOAN_DEMO.md` — mật khẩu chung `BlueAddress@2026` |
| Ảnh mẫu | 2–3 ảnh mặt tiền nhà trong thư mục Tải xuống |

Chạy tự động toàn bộ để chắc chắn môi trường ổn: `BASE_URL=https://<máy chủ> npx playwright test --project=demo` (≈ 4 phút).

---

## 1. Tạo hồ sơ nhà chưa có số — 5 phút · `diachinh`
1. Menu **Hồ sơ số nhà → Lập hồ sơ mới**.
2. Bấm **Lấy GPS** (hoặc bấm vào bản đồ bên phải) → hệ thống tự điền **Khu phố** theo ranh giới và **Tuyến** gần nhất (< 80 m).
3. **Trạng thái số**: *Chưa có số*. Nhập **Chủ hộ**, **Người đại diện**, **Địa chỉ cũ** (địa chỉ hiện trạng), CCCD, điện thoại.
4. **Lưu** → mở trang chi tiết: mã hồ sơ `TANAN-xxxxxx`, CCCD/SĐT hiển thị đã che (`0722****1234`).
5. Tab **Hình ảnh** → **Tải ảnh lên** → ảnh hiện ngay (ảnh tự nén, tạo ảnh thu nhỏ).
6. Nhấn mạnh: biểu tượng con mắt cạnh CCCD chỉ hiện với người có quyền `house.view_pii`, mỗi lần xem được ghi nhật ký.

## 2. Cập nhật địa chỉ cũ và mới — 4 phút · `diachinh`
1. Mở hồ sơ vừa tạo (hoặc hồ sơ bất kỳ đã có số) → **Sửa**.
2. Đổi **Số nhà hiện tại** (vd. 10 → 12), sửa **Địa chỉ cũ**; để trống **Địa chỉ mới** → hệ thống tự sinh `{số} {tuyến}, {khu phố}, {phường}, {tỉnh}`.
3. **Lưu** → trang chi tiết hiện đồng thời *Địa chỉ cũ* và *Địa chỉ mới*.
4. Tab **Lịch sử → Số nhà, địa chỉ**: dòng *10 → 12*, người sửa, thời điểm. Tab **Thay đổi trường**: giá trị cũ/mới từng trường.
5. Sửa số sau 48 giờ (thời hạn khóa, cấu hình QT-08) bắt buộc nhập lý do — có thể nêu thêm.

## 3. Khảo sát bằng thiết bị di động — 8 phút · điện thoại `khaosat01` + web `diachinh`
1. Điện thoại: tab **Bản đồ** → **Lập hồ sơ** (hoặc tab Nhiệm vụ → **Khảo sát nhà**): chụp ảnh mặt tiền, GPS tự lấy (hiện độ chính xác), nhập chủ hộ, số nhà (có nút gợi ý số).
2. **Bật chế độ máy bay** giữa chừng → tiếp tục nhập hồ sơ thứ hai, **Lưu**: biểu tượng trạng thái mạng chuyển *ngoại tuyến* và hiện số bản ghi chờ đồng bộ (Tài khoản → hàng đợi đồng bộ).
3. Tắt chế độ máy bay → hàng đợi tự đẩy (backoff 5 giây ×2), bản ghi chuyển *Đã đồng bộ*. Mỗi bản ghi có `Idempotency-Key`, gửi lại không tạo trùng.
4. Web: **Bản đồ số** → hai điểm mới xuất hiện ngay (bấm điểm → popup thông tin, ảnh vừa chụp trong hồ sơ).
5. Kiểm chứng tự động: `e2e/demo/03-*.spec.ts` + integration test `MobileTests` (đồng bộ, xung đột 409, idempotency).

## 4. Chuyển hồ sơ sang kiểm tra — 4 phút · `khaosat01` → `kiemtra`
1. (A) `khaosat01` mở hồ sơ vừa khảo sát → **Duyệt hồ sơ → Chuyển kiểm tra** → xác nhận. Nhãn giai đoạn: *Chờ kiểm tra*.
2. Menu duyệt của `khaosat01` **không có** *Kiểm tra đạt / Phê duyệt*.
3. (B) `kiemtra` — chuông thông báo tăng số (cập nhật thời gian thực), bấm thông báo → mở đúng hồ sơ; menu có *Kiểm tra đạt*, *Trả lại để hiệu chỉnh*.

## 5. Trả lại hồ sơ sai để hiệu chỉnh — 4 phút · `kiemtra` → `khaosat01`
1. (B) `kiemtra` → **Duyệt hồ sơ → Trả lại để hiệu chỉnh** → nhập lý do (bắt buộc), vd. *"Ảnh mặt tiền bị mờ"*.
2. Tab **Lịch sử → Duyệt**: hành động, lý do, người, thời điểm.
3. (A) `khaosat01` nhận thông báo kèm lý do; hồ sơ trở về giai đoạn *Đề xuất* để sửa rồi chuyển kiểm tra lại.

## 6. Phê duyệt — 4 phút · `khaosat01`, `lanhdao`
1. `kiemtra` bấm **Kiểm tra đạt** cho hồ sơ.
2. `khaosat01` mở hồ sơ: **không có** nút *Phê duyệt*. Mở `https://<máy chủ>/api/docs` (Swagger) gọi `POST /api/v1/houses/review` `{action:"Approve"}` bằng token `khaosat01` → **403** (kiểm tra quyền ở API, không chỉ ẩn nút).
3. `lanhdao` → **Duyệt hồ sơ → Phê duyệt** → *Đã duyệt*; tiếp **Ký duyệt** nếu quy trình yêu cầu.

## 7. Tra cứu đa điều kiện — 4 phút · `diachinh`
1. **Danh sách hồ sơ**: ô tìm kiếm nhận *mã hồ sơ*, *số nhà + tên đường* (vd. `27 Hùng Vương`), *chủ hộ / người đại diện* (không dấu cũng được), *CCCD/SĐT* (tìm chính xác qua mã băm).
2. Kết hợp bộ lọc **Khu phố**, **Tuyến đường**, **Trạng thái số**, **Giai đoạn duyệt**, **Biển số**, ngày tạo; các thẻ KPI phía trên lọc nhanh.
3. Bộ lọc lưu trên URL → sao chép đường dẫn gửi đồng nghiệp mở đúng kết quả.

## 8. Bản đồ và chỉ đường — 5 phút · `diachinh`
1. **Bản đồ số**: nhà gom cụm theo mức thu phóng, tải theo vùng nhìn; bảng bên phải liệt kê nhà trong khung nhìn.
2. Từ hồ sơ bấm **Xem trên bản đồ** → bản đồ bay tới nhà, mở popup.
3. Popup → **Chỉ đường**: điểm đi mặc định là trụ sở UBND (cấu hình), có thể chọn trên bản đồ → tuyến đường vẽ trên bản đồ, quãng đường và thời gian (OSRM).
4. Chuột phải trên bản đồ → *Nhà trong bán kính 100 m*, *Lập hồ sơ nhà tại vị trí này*.
5. Đổi bản đồ nền; nếu nền chính lỗi > 30% ô trong 10 giây hệ thống tự chuyển nền dự phòng.

## 9. Phát hiện trùng số — 4 phút · `diachinh`
1. **Lập hồ sơ mới** trên tuyến có nhà số 25, nhập số **25** → ngay khi gõ, cảnh báo đỏ *trùng số* kèm nút **Xem hồ sơ trùng**; nhập số chẵn bên lẻ → cảnh báo sai phía.
2. **Lưu** vẫn được (hiện trạng thực tế) → hồ sơ gắn cờ cảnh báo.
3. **Cảnh báo trùng/sai quy tắc** → **Kiểm tra ngay** (job tự chạy 01:00 hằng ngày và 30 giây sau khi hồ sơ đổi) → danh sách có cả hai hồ sơ; xử lý: *Đang xử lý / Đã xử lý / Bỏ qua*.

## 10. Cập nhật tình trạng biển — 4 phút · `diachinh` → `thicong01`
1. `diachinh`: **Biển số nhà → Cấp biển** cho một nhà đã có số (hình thức *Cấp mới*).
2. `thicong01` (web hoặc app tab **Nhiệm vụ**): tìm biển → **Xác nhận gắn** → *Đã gắn*, chụp ảnh hiện trường, ghi tọa độ → **Lưu**. Trạng thái *Đã gắn*, ngày gắn.
3. *Chưa gắn được* bắt buộc lý do (chủ nhà vắng, tường không phù hợp…). Lịch sử vòng đời biển trong chi tiết biển và tab **Lịch sử → Biển số** của hồ sơ.

## 11. Báo cáo tiến độ — 5 phút · `lanhdao`
1. **Bảng điều khiển**: KPI (số nhà, đã khảo sát, đã đánh số, đã gắn biển, hồ sơ chờ duyệt…), bản đồ chuyên đề theo khu phố, biểu đồ **Tiến độ theo khu phố (%)** gồm Khảo sát / Đánh số / Gắn biển / **Phê duyệt**.
2. Ghi nhớ cột *Phê duyệt* của một khu phố → phê duyệt 1 hồ sơ ở tình huống 6 → tải lại bảng điều khiển: con số tăng ngay (không có bộ nhớ đệm).
3. **Báo cáo**: 7 báo cáo theo tiêu chí, bấm số liệu để xem danh sách hồ sơ; xuất Excel/PDF có quốc hiệu, chữ ký.

## 12. Xuất danh sách — 3 phút · `diachinh`
1. **Danh sách hồ sơ** → lọc Khu phố + Trạng thái số → **Xuất dữ liệu → Xuất Excel** (theo bộ lọc, cột đang chọn; CCCD/SĐT che nếu không có quyền xem).
2. **Xuất dữ liệu → Xuất GeoJSON lớp nhà** → mở trong QGIS/geojson.io. Bản đồ số → **Xuất lớp** (GeoJSON/KML) cho tuyến, ranh giới.

## 13. Kiểm tra nhật ký — 3 phút · `admin`
1. **Quản trị → Nhật ký hệ thống**: lọc theo người dùng, loại đối tượng, hành động, từ khóa/mã đối tượng.
2. Mỗi dòng: thời điểm, tài khoản, hành động (Thêm/Sửa/Xóa/Đăng nhập/Xem CCCD…), đối tượng, IP; mở chi tiết để xem giá trị cũ → mới từng trường (PII đã che).
3. Từ hồ sơ: tab **Lịch sử → Nhật ký đầy đủ**. Xuất Excel nhật ký.

## 14. Gợi ý số nhà tự động — 6 phút · `diachinh`
1. Trên một tuyến có hai nhà liền kề số **1** và **3** (cùng phía lẻ), **Lập hồ sơ mới**, đặt vị trí **giữa** hai nhà.
2. Bấm **Gợi ý số** → hệ thống tính lý trình dọc tuyến, phía (trái/phải theo hướng tuyến), hai nhà lân cận → đề xuất **số phụ** (vd. `1A`, theo cấu hình kiểu số phụ QT-08 / TT 08/2024) kèm giải thích và phương án khác.
3. **Dùng số này** → **Lưu** → lịch sử ghi *cấp mới từ gợi ý*, người xác nhận, thời điểm.
4. Nhà mới ở đầu/cuối tuyến hoặc khoảng trống → đề xuất số chính kế tiếp đúng chẵn/lẻ; cách đánh số theo mét (khoảng cách) cấu hình theo tuyến.

---

## Thao tác ngẫu nhiên — gợi ý trả lời
- **Phân quyền theo địa bàn**: đăng nhập `kp1_canbo` → chỉ thấy dữ liệu Khu phố 1 (lọc ở API, QT-06).
- **Phương án đánh số** (PA-01..04): tạo phương án cho một tuyến → sinh số → sửa tay → trình → duyệt → số chính thức + lịch sử + biển.
- **Hồ sơ hành chính**: tiếp nhận → … → in GCN số nhà có sơ đồ vị trí, QR, **ký số** demo, kiểm tra chữ ký.
- **Cổng công khai** `/tra-cuu/`: tra số nhà không cần đăng nhập, không hiện PII; quét QR trên biển → trang nhà; gửi phản ánh.
- **Sao lưu/phục hồi**, **Giám sát**, **API tích hợp LGSP**: Quản trị hệ thống.
- **Nhập Excel** bộ dữ liệu của bên mời thầu: **Nhập dữ liệu Excel/GeoJSON** → tự ghép cột → kiểm tra → nhập → hoàn tác lô.
