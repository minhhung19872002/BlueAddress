#!/usr/bin/env python3
"""Sinh tài liệu từ hệ thống đang chạy (SPEC §19):
  docs/openapi.json                       ← GET {API}/api/v1/swagger.json
  docs/BlueAddress.postman_collection.json ← từ openapi.json (biến baseUrl, token, apiKey)
  docs/CAU_TRUC_CSDL.md                   ← information_schema (bảng, cột, kiểu, mô tả) + ERD Mermaid từ khóa ngoại
  docs/MA_TRAN_PHAN_QUYEN.md              ← bảng roles / permissions / role_permissions (seed)

Chạy (API + PostGIS dev đang chạy):
  python tools/docs-gen/gen_docs.py [--api http://localhost:5080] [--container blueaddress-dev-postgis-1]
Không dùng thư viện ngoài. Kết nối CSDL qua `docker exec <container> psql` (máy dev không cần cài psql).
"""
import argparse
import json
import subprocess
import sys
import urllib.request
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "docs"

# Mô tả nghiệp vụ của từng bảng (tên bảng do EF Core sinh theo snake_case).
TABLES = {
    "admin_units": "Đơn vị hành chính: tỉnh, xã/phường, khu phố/ấp (DM-01), ranh giới đa giác",
    "streets": "Tuyến đường, hẻm (DM-02): hình học, phía số lẻ, cách đánh số, hẻm cha",
    "street_hamlets": "Tuyến đi qua khu phố nào (n-n)",
    "street_signs": "Biển tên đường (DM-05)",
    "houses": "Hồ sơ số nhà (HS): số hiện tại, phía, vị trí, chủ hộ (CCCD/SĐT mã hóa), trạng thái, giai đoạn duyệt",
    "house_address_history": "Lịch sử số nhà / địa chỉ (HS-06): cấp mới, cấp đổi, điều chỉnh",
    "house_change_log": "Lịch sử thay đổi từng trường hồ sơ (HS-06)",
    "house_location_history": "Lịch sử hiệu chỉnh vị trí (HS-05, HS-06)",
    "house_photos": "Ảnh hồ sơ (MinIO), ảnh thu nhỏ",
    "house_review_events": "Các bước duyệt hồ sơ (HS-07): chuyển kiểm tra, trả lại, phê duyệt, ký",
    "house_plates": "Biển số nhà (BS-01..04): số biển, hình thức cấp, trạng thái",
    "house_plate_events": "Vòng đời biển số: cấp, gắn, chưa gắn được, thu hồi",
    "rule_warnings": "Cảnh báo trùng số / sai quy tắc (§9), fingerprint ổn định",
    "numbering_plans": "Phương án đánh số (PA-01..04)",
    "numbering_plan_items": "Nhà trong phương án: số đề xuất, sửa tay",
    "campaigns": "Đợt khảo sát / thi công (KS-01, TC-01)",
    "zones": "Phân vùng của đợt (PostGIS)",
    "zone_streets": "Tuyến thuộc phân vùng",
    "field_tasks": "Nhiệm vụ hiện trường (KS-02/03, TC-02)",
    "field_task_houses": "Nhà thuộc nhiệm vụ, kết quả nghiệm thu",
    "field_task_events": "Nhật ký nhiệm vụ: giao, nhận, nộp, nghiệm thu",
    "daily_plans": "Kế hoạch theo ngày (KS-05)",
    "admin_dossiers": "Hồ sơ hành chính (HC-01..03): số HS-YYYY-nnnnnn, hạn trả",
    "dossier_steps": "Các bước xử lý hồ sơ hành chính",
    "dossier_notes": "Ghi chú / ý kiến xử lý",
    "dossier_attachments": "Tệp đính kèm hồ sơ hành chính, GCN đã ký",
    "citizen_feedback": "Phản ánh, đề nghị của người dân (cổng công khai)",
    "notifications": "Thông báo trong hệ thống (TB-01)",
    "reminders": "Nhắc hạn (TB-02), chống trùng 23 giờ",
    "users": "Người dùng (QT-03): phạm vi dữ liệu QT-06, khóa đăng nhập",
    "roles": "Vai trò (QT-04)",
    "permissions": "Danh mục quyền (QT-05)",
    "role_permissions": "Quyền của vai trò",
    "user_roles": "Vai trò của người dùng",
    "departments": "Phòng ban",
    "refresh_tokens": "Refresh token (xoay vòng, phát hiện dùng lại) QT-01",
    "audit_logs": "Nhật ký hệ thống (QT-07): người, thời điểm, đối tượng, giá trị cũ/mới (PII che)",
    "system_settings": "Cấu hình hệ thống (QT-08, QT-09)",
    "building_types": "Danh mục loại công trình",
    "usage_statuses": "Danh mục hiện trạng sử dụng",
    "record_statuses": "Danh mục trạng thái hồ sơ (cấu hình được)",
    "import_batches": "Lô nhập dữ liệu (DM-06), hoàn tác lô",
    "import_mapping_templates": "Mẫu ghép cột khi nhập",
    "idempotency_records": "Khóa Idempotency-Key của app di động (DD-06)",
    "counters": "Bộ đếm sinh mã (mã hồ sơ, số hồ sơ hành chính)",
    "backup_jobs": "Lịch sử sao lưu / phục hồi / thử nghiệm phục hồi (§17.5)",
    "client_telemetry": "Đo lường phía trình duyệt: lỗi JS, thời gian tải bản đồ (QT-10)",
    "api_clients": "Hệ thống kết nối API tích hợp LGSP (§18): phạm vi, băm khóa bí mật",
    "api_call_logs": "Nhật ký gọi API tích hợp",
    "__ef_migrations": "Lịch sử migration EF Core",
}
COLUMNS = {
    "id": "Khóa chính (UUIDv7)",
    "created_at": "Thời điểm tạo (UTC)", "created_by": "Người tạo", "updated_at": "Thời điểm sửa", "updated_by": "Người sửa",
    "is_deleted": "Đã xóa mềm", "deleted_at": "Thời điểm xóa", "deleted_by": "Người xóa", "xmin": "Phiên bản (khóa lạc quan)",
    "commune_id": "Xã/phường (đa đơn vị)", "hamlet_id": "Khu phố", "street_id": "Tuyến đường", "house_id": "Hồ sơ nhà",
    "geom": "Hình học (EPSG:4326)", "location": "Vị trí điểm (EPSG:4326)", "boundary": "Ranh giới đa giác",
    "owner_id_number_enc": "CCCD chủ hộ (AES-256-GCM)", "owner_id_number_hash": "HMAC CCCD để tìm chính xác",
    "owner_phone_enc": "SĐT (AES-256-GCM)", "owner_phone_hash": "HMAC SĐT", "chainage_m": "Lý trình dọc tuyến (m)",
    "computed_side": "Phía tính theo hình học", "house_code": "Mã định danh hồ sơ", "current_number": "Số nhà hiện tại",
    "review_stage": "Giai đoạn duyệt", "number_status": "Trạng thái số", "secret_hash": "SHA-256 khóa bí mật",
}
SKIP = {"spatial_ref_sys", "geography_columns", "geometry_columns"}


def psql(container: str, sql: str) -> list[list[str]]:
    out = subprocess.run(
        ["docker", "exec", container, "psql", "-U", "blueaddress", "-d", "blueaddress", "-At", "-F", "\t", "-c", sql],
        check=True, capture_output=True, text=True, encoding="utf-8",
    ).stdout
    return [line.split("\t") for line in out.splitlines() if line]


def openapi(api: str) -> dict:
    with urllib.request.urlopen(f"{api}/api/v1/swagger.json") as r:
        spec = json.load(r)
    (DOCS / "openapi.json").write_text(json.dumps(spec, ensure_ascii=False, indent=2), encoding="utf-8")
    return spec


def postman(spec: dict) -> int:
    folders: dict[str, list] = defaultdict(list)
    for path, ops in spec.get("paths", {}).items():
        for method, op in ops.items():
            if method not in ("get", "post", "put", "delete", "patch"):
                continue
            tag = (op.get("tags") or ["Khác"])[0]
            integration = path.startswith("/api/integration")
            url_path = path.lstrip("/").replace("{", ":").replace("}", "")
            req = {
                "name": op.get("summary") or f"{method.upper()} {path}",
                "request": {
                    "method": method.upper(),
                    "header": [{"key": "X-Api-Key", "value": "{{apiKey}}"}] if integration and "oauth" not in path else [{"key": "X-BA-Client", "value": "postman"}],
                    "url": {"raw": "{{baseUrl}}/" + url_path, "host": ["{{baseUrl}}"], "path": url_path.split("/"),
                            "query": [{"key": p["name"], "value": "", "disabled": True} for p in op.get("parameters", []) if p.get("in") == "query"]},
                },
            }
            if "requestBody" in op and "application/json" in op["requestBody"].get("content", {}):
                req["request"]["body"] = {"mode": "raw", "raw": "{}", "options": {"raw": {"language": "json"}}}
            if path.endswith("oauth/token"):
                req["request"]["body"] = {"mode": "urlencoded", "urlencoded": [
                    {"key": "grant_type", "value": "client_credentials"}, {"key": "client_id", "value": "{{clientId}}"}, {"key": "client_secret", "value": "{{clientSecret}}"}]}
            folders[("Tích hợp LGSP – " if integration else "") + tag].append(req)
    coll = {
        "info": {"name": "BlueAddress API", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json",
                 "description": "Sinh từ docs/openapi.json (tools/docs-gen). API nội bộ: Bearer {{token}} (POST /api/v1/auth/login). API tích hợp: X-Api-Key {{apiKey}} hoặc OAuth2."},
        "auth": {"type": "bearer", "bearer": [{"key": "token", "value": "{{token}}", "type": "string"}]},
        "variable": [{"key": k, "value": v} for k, v in
                     [("baseUrl", "http://localhost:5080"), ("token", ""), ("apiKey", ""), ("clientId", ""), ("clientSecret", "")]],
        "item": [{"name": k, "item": v} for k, v in sorted(folders.items())],
    }
    (DOCS / "BlueAddress.postman_collection.json").write_text(json.dumps(coll, ensure_ascii=False, indent=2), encoding="utf-8")
    return sum(len(v) for v in folders.values())


def db_doc(container: str) -> int:
    cols = psql(container, """
        select c.table_name, c.column_name, c.data_type, c.udt_name, c.is_nullable, coalesce(c.character_maximum_length::text,''),
               coalesce(c.column_default,'')
        from information_schema.columns c join information_schema.tables t on t.table_name=c.table_name and t.table_schema=c.table_schema
        where c.table_schema='public' and t.table_type='BASE TABLE' order by c.table_name, c.ordinal_position""")
    pks = {(r[0], r[1]) for r in psql(container, """
        select tc.table_name, kcu.column_name from information_schema.table_constraints tc
        join information_schema.key_column_usage kcu on kcu.constraint_name=tc.constraint_name and kcu.table_schema=tc.table_schema
        where tc.table_schema='public' and tc.constraint_type='PRIMARY KEY'""")}
    fks = psql(container, """
        select cl.relname, a.attname, fcl.relname
        from pg_constraint con join pg_class cl on cl.oid=con.conrelid join pg_class fcl on fcl.oid=con.confrelid
        join pg_namespace n on n.oid=cl.relnamespace join pg_attribute a on a.attrelid=con.conrelid and a.attnum=con.conkey[1]
        where con.contype='f' and n.nspname='public' order by 1,2""")
    idx = psql(container, "select tablename, indexname, indexdef from pg_indexes where schemaname='public' order by 1,2")
    fk_of = {(t, c): ft for t, c, ft in fks}
    by_table: dict[str, list] = defaultdict(list)
    for t, c, dt, udt, nullable, ln, default in cols:
        if t in SKIP:
            continue
        typ = udt if dt in ("USER-DEFINED", "ARRAY") else dt
        if ln:
            typ += f"({ln})"
        by_table[t].append((c, typ, nullable == "YES", default))
    idx_of: dict[str, list] = defaultdict(list)
    for t, name, d in idx:
        if t in by_table and not name.startswith("pk_"):
            kind = "GIST" if " gist " in d.lower() else "GIN (trigram)" if "gin" in d.lower() else "B-tree"
            idx_of[t].append(f"`{name}` {kind}{' UNIQUE' if 'UNIQUE' in d else ''}")

    out = ["# Cấu trúc cơ sở dữ liệu", "",
           "> Sinh tự động từ CSDL đang chạy bằng `python tools/docs-gen/gen_docs.py` — không sửa tay. "
           "PostgreSQL 16 + PostGIS 3.4, tên bảng/cột snake_case (EF Core). Enum lưu dạng chuỗi tiếng Anh, nhãn tiếng Việt ở `/api/v1/meta/enums`.", "",
           f"Tổng số bảng nghiệp vụ: **{len(by_table)}**. Bảng có `is_deleted` dùng xóa mềm; `xmin` là cột hệ thống dùng làm khóa lạc quan.", "",
           "## Sơ đồ quan hệ (ERD)", "", "```mermaid", "erDiagram"]
    seen = set()
    for t, c, ft in fks:
        if t in SKIP or ft in SKIP or (t, ft, c) in seen:
            continue
        seen.add((t, ft, c))
        if c in ("created_by", "updated_by", "deleted_by"):
            continue
        out.append(f"    {ft} ||--o{{ {t} : \"{c}\"")
    out += ["```", "", "## Danh sách bảng", ""]
    out += [f"- [`{t}`](#{t.replace('_', '_')}) — {TABLES.get(t, '')}" for t in sorted(by_table)]
    for t in sorted(by_table):
        out += ["", f"## {t}", "", TABLES.get(t, ""), "", "| Cột | Kiểu | Null | Khóa | Mô tả |", "|---|---|---|---|---|"]
        for c, typ, nullable, default in by_table[t]:
            key = "PK" if (t, c) in pks else (f"FK → `{fk_of[(t, c)]}`" if (t, c) in fk_of else "")
            out.append(f"| `{c}` | {typ} | {'có' if nullable else ''} | {key} | {COLUMNS.get(c, '')} |")
        if idx_of[t]:
            out += ["", "Chỉ mục: " + ", ".join(idx_of[t])]
    (DOCS / "CAU_TRUC_CSDL.md").write_text("\n".join(out) + "\n", encoding="utf-8")
    return len(by_table)


def perm_matrix(container: str) -> int:
    roles = psql(container, "select id, code, name from roles where not is_deleted order by is_system desc, name")
    perms = psql(container, 'select code, name, "group" from permissions order by "group", sort_order, code')
    granted = {(r, p) for r, p in psql(container, "select role_id, permission_code from role_permissions")}
    users = psql(container, """select r.code, string_agg(u.username, ', ' order by u.username) from user_roles ur
        join roles r on r.id=ur.role_id join users u on u.id=ur.user_id where not u.is_deleted group by r.code""")
    users_of = dict(users)
    out = ["# Ma trận phân quyền", "",
           "> Sinh tự động từ dữ liệu seed (`roles`, `permissions`, `role_permissions`) bằng `python tools/docs-gen/gen_docs.py`. "
           "Vai trò và quyền cấu hình được tại **Quản trị → Vai trò & phân quyền** (QT-04, QT-05); phạm vi dữ liệu theo người dùng (QT-06).", "",
           "## Vai trò", "", "| Mã | Tên vai trò | Tài khoản demo |", "|---|---|---|"]
    out += [f"| `{code}` | {name} | {users_of.get(code, '')} |" for _, code, name in roles]
    out += ["", "## Ma trận", "", "| Nhóm | Quyền | Mã | " + " | ".join(n for _, _, n in roles) + " |",
            "|---|---|---|" + "|".join([":-:"] * len(roles)) + "|"]
    for code, name, group in perms:
        out.append(f"| {group} | {name} | `{code}` | " + " | ".join("✔" if (rid, code) in granted else "" for rid, _, _ in roles) + " |")
    (DOCS / "MA_TRAN_PHAN_QUYEN.md").write_text("\n".join(out) + "\n", encoding="utf-8")
    return len(perms)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", default="http://localhost:5080")
    ap.add_argument("--container", default="blueaddress-dev-postgis-1")
    a = ap.parse_args()
    DOCS.mkdir(exist_ok=True)
    spec = openapi(a.api)
    print(f"openapi.json: {sum(len(v) for v in spec['paths'].values())} thao tác")
    print(f"Postman: {postman(spec)} yêu cầu")
    print(f"CAU_TRUC_CSDL.md: {db_doc(a.container)} bảng")
    print(f"MA_TRAN_PHAN_QUYEN.md: {perm_matrix(a.container)} quyền")


if __name__ == "__main__":
    sys.exit(main())
