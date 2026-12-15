# BlueAddress Hiện trường (Flutter) — Giai đoạn 5: DD-01..07

Ứng dụng cho cán bộ khảo sát / thi công: Android + bản web (PWA) dùng chung mã.

## Chạy
```
flutter pub get
dart run sqflite_common_ffi_web:setup        # chỉ khi cập nhật sqflite web (đã commit web/sqlite3.wasm, web/sqflite_sw.js)
flutter test                                  # thuật toán đánh số, hàng đợi đồng bộ, kho SQLite ngoại tuyến
flutter run -d chrome --web-port 5090 --dart-define=API_URL=http://localhost:5080
flutter build apk --dart-define=API_URL=https://<máy chủ>   # cần chấp nhận Android SDK licenses: flutter doctor --android-licenses
```
API dev cho phép CORS từ `http://localhost:5090` (`Cors:Origins` trong `appsettings.Development.json`). Production: phục vụ bản web cùng origin với API (nginx) (đặt `API_URL` là địa chỉ đó) hoặc thêm origin vào `Cors:Origins`.

## Kiến trúc
| Tệp | Vai trò |
|---|---|
| `lib/core/api.dart` | Dio; access token trong bộ nhớ, refresh token trong `flutter_secure_storage` (Keystore); 401 → refresh 1 lần rồi gọi lại |
| `lib/core/db.dart` | SQLite (`sqflite`, web: `sqflite_common_ffi_web`): `houses` (bản sao trong phạm vi), `sync_queue`, `tiles`, `files` (ảnh chụp ngoại tuyến), `kv` |
| `lib/core/sync.dart` | DD-06: hàng đợi Chờ → Đang đồng bộ → Đã đồng bộ / Lỗi / Xung đột; backoff 5 s ×2 tới 10 phút; `Idempotency-Key` = UUID bản ghi; 409 → so sánh và chọn; kéo `GET /mobile/bootstrap` + `GET /mobile/houses?since=&after=` |
| `lib/core/repo.dart` | Logic ngoại tuyến: tuyến gần nhất, khu phố theo ranh giới, nhà trong 30 m, gợi ý số (online: API; offline: `domain/numbering.dart`, ghi "cần xác nhận lại"), kiểm tra giống web |
| `lib/core/tiles.dart` | Bộ đệm ô bản đồ trong SQLite + tải trước theo khu được phân công. Không dùng `flutter_map_tile_caching` (ObjectBox, không chạy trên web). Máy chủ OSM công cộng cấm tải hàng loạt → gói ngoại tuyến lấy từ nền dự phòng |
| `lib/domain/numbering.dart` | Bản Dart của `Application/Numbering` (HouseNumber, ParityRules, GeoMath.Locate, NumberSuggester, StreetKey) — sửa C# thì sửa cả đây |

## Quy tắc
- Mọi thao tác ghi: lưu SQLite trước, rồi xếp hàng đồng bộ. Hồ sơ đang chờ đẩy lên không bị bản kéo về ghi đè.
- CCCD/SĐT chỉ nằm trong payload hàng đợi, không lưu trong bản sao `houses`; sửa hồ sơ: để trống = không đổi.
- Đổi người dùng trên cùng máy → xóa dữ liệu cục bộ. Đăng xuất có tùy chọn xóa (khi đã đồng bộ hết).
- Trạng thái mạng xác nhận qua `/health` (không tin hoàn toàn `connectivity_plus`).
