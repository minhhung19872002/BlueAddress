import 'dart:async';
import 'dart:math' as math;
import 'dart:ui' as ui;

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/painting.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:sqflite/sqflite.dart';

import 'db.dart';

/// DD-03 offline basemap: tiles are cached in SQLite on first view and can be bulk-downloaded
/// for the assigned area. (flutter_map_tile_caching needs ObjectBox, which does not run on the web PWA.)
class CachedTileProvider extends TileProvider {
  CachedTileProvider(this.db, {Dio? dio}) : _dio = dio ?? Dio(BaseOptions(responseType: ResponseType.bytes, headers: {'User-Agent': 'BlueAddress-mobile'}));
  final LocalDb db;
  final Dio _dio;

  @override
  ImageProvider getImage(TileCoordinates coordinates, TileLayer options) => CachedTileImage(getTileUrl(coordinates, options), this);

  Future<Uint8List?> load(String url) async {
    final r = await db.db.query('tiles', columns: ['bytes'], where: 'key = ?', whereArgs: [url]);
    if (r.isNotEmpty) return r.first['bytes'] as Uint8List;
    try {
      final res = await _dio.get<List<int>>(url);
      final bytes = Uint8List.fromList(res.data!);
      await db.db.insert('tiles', {'key': url, 'bytes': bytes, 'at': DateTime.now().millisecondsSinceEpoch}, conflictAlgorithm: ConflictAlgorithm.replace);
      return bytes;
    } catch (_) {
      return null;
    }
  }

  static String urlFor(String template, int z, int x, int y, {List<String> subdomains = const ['a', 'b', 'c']}) => template
      .replaceAll('{z}', '$z')
      .replaceAll('{x}', '$x')
      .replaceAll('{y}', '$y')
      .replaceAll('{s}', subdomains[(x + y) % subdomains.length]);

  static (int, int) tileXY(double lng, double lat, int z) {
    final n = math.pow(2, z).toDouble();
    final x = ((lng + 180) / 360 * n).floor();
    final latRad = lat * math.pi / 180;
    final y = ((1 - math.log(math.tan(latRad) + 1 / math.cos(latRad)) / math.pi) / 2 * n).floor();
    return (x, y);
  }

  /// Tiles covering a bbox for zoom levels [minZ..maxZ].
  static List<(int, int, int)> tilesFor(double minLng, double minLat, double maxLng, double maxLat, int minZ, int maxZ) {
    final out = <(int, int, int)>[];
    for (var z = minZ; z <= maxZ; z++) {
      final (x0, y1) = tileXY(minLng, minLat, z);
      final (x1, y0) = tileXY(maxLng, maxLat, z);
      for (var x = x0; x <= x1; x++) {
        for (var y = y0; y <= y1; y++) {
          out.add((z, x, y));
        }
      }
    }
    return out;
  }

  /// Bulk download with progress; skips tiles already cached. Returns (downloaded, failed).
  Future<(int, int)> download(String template, List<(int, int, int)> tiles, {void Function(int done, int total)? onProgress, bool Function()? cancelled}) async {
    var done = 0, ok = 0, fail = 0;
    const parallel = 4;
    for (var i = 0; i < tiles.length; i += parallel) {
      if (cancelled?.call() == true) break;
      final chunk = tiles.sublist(i, math.min(i + parallel, tiles.length));
      final res = await Future.wait(chunk.map((t) => load(urlFor(template, t.$1, t.$2, t.$3))));
      for (final r in res) {
        r == null ? fail++ : ok++;
      }
      done += chunk.length;
      onProgress?.call(done, tiles.length);
    }
    return (ok, fail);
  }

  Future<int> cachedCount() async => Sqflite.firstIntValue(await db.db.rawQuery('SELECT COUNT(*) FROM tiles')) ?? 0;
  Future<void> clear() => db.db.delete('tiles');
}

class CachedTileImage extends ImageProvider<CachedTileImage> {
  const CachedTileImage(this.url, this.provider);
  final String url;
  final CachedTileProvider provider;

  @override
  Future<CachedTileImage> obtainKey(ImageConfiguration configuration) => SynchronousFuture(this);

  @override
  ImageStreamCompleter loadImage(CachedTileImage key, ImageDecoderCallback decode) => OneFrameImageStreamCompleter(_load(decode));

  Future<ImageInfo> _load(ImageDecoderCallback decode) async {
    final bytes = await provider.load(url);
    if (bytes == null) throw StateError('Tile unavailable offline: $url');
    final codec = await decode(await ui.ImmutableBuffer.fromUint8List(bytes));
    final frame = await codec.getNextFrame();
    return ImageInfo(image: frame.image);
  }

  @override
  bool operator ==(Object other) => other is CachedTileImage && other.url == url;
  @override
  int get hashCode => url.hashCode;
}

/// Basemap templates (same keys as the web BaseMap).
const basemaps = {
  'osm': ('https://tile.openstreetmap.org/{z}/{x}/{y}.png', '© OpenStreetMap', 19),
  'esri-street': ('https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}', '© Esri, HERE, Garmin, OpenStreetMap', 17),
  'esri': ('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', '© Esri, Maxar, Earthstar Geographics', 18),
};
