# osm-streets-import (DM-03)

Lấy các tuyến **có tên** từ OpenStreetMap (Overpass API) trong một khung tọa độ và nhập vào danh mục đường/hẻm của BlueAddress
qua `POST /api/v1/streets/import-geojson`.

- Các đoạn (way) cùng tên được gộp thành một tuyến; tuyến đã có (khớp OsmId, tên hoặc tên khác) được giữ nguyên
  hình học trừ khi dùng `--overwrite`; tuyến mới được tạo với mã `OSMxxx`.
- Hướng tuyến lấy theo hướng vẽ trên OSM — **kiểm tra và đảo chiều** cho đúng hướng đánh số ở màn hình *Danh mục → Đường, hẻm*.
- Chạy `--dry-run` trước để xem danh sách sẽ tạo/cập nhật.

```bash
# Linux/macOS
BA_PASSWORD=... ./import.sh --bbox 10.5283,106.4025,10.5427,106.4245 --api http://localhost:5080 --user admin --dry-run
# Windows PowerShell
$env:BA_PASSWORD='...'; ./import.ps1 -Bbox "10.5283,106.4025,10.5427,106.4245" -Api http://localhost:5080 -User admin -DryRun
# Đã có tệp GeoJSON (xuất từ QGIS, hoặc từ geojson.io):
./import.sh --file duong.geojson --user admin
```

Biến môi trường `OVERPASS_URL` cho phép dùng máy chủ Overpass khác (máy chủ công cộng có thể giới hạn/chặn truy vấn,
khi đó dùng `https://overpass.private.coffee/api/interpreter`, máy chủ Overpass nội bộ, hoặc tải tệp `.osm.pbf` từ
Geofabrik → lọc bằng `osmium tags-filter` → `ogr2ogr -f GeoJSON` rồi dùng `--file`).

Yêu cầu: `curl`, `python3` (không cần thư viện ngoài).
