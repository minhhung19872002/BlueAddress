import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';

import '../domain/numbering.dart';
import 'api.dart';
import 'db.dart';
import 'repo.dart';
import 'sync.dart';
import 'tasks.dart';
import 'tiles.dart';

/// Root state: session (DD-01), permissions → menu, theme, and the offline services.
class AppState extends ChangeNotifier {
  AppState._(this.api, this.db, this.sync, this.repo, this.tiles) : tasks = TaskStore(api, db, sync);

  final Api api;
  final LocalDb db;
  final SyncService sync;
  final HouseRepo repo;
  final CachedTileProvider tiles;
  /// DD-04 nhiệm vụ được giao (cached for offline use).
  final TaskStore tasks;
  Map<String, dynamic>? me;
  bool ready = false;
  ThemeMode themeMode = ThemeMode.system;

  static Future<AppState> create({Api? api, LocalDb? db}) async {
    final a = api ?? Api();
    final d = db ?? await LocalDb.open();
    late final SyncService s;
    s = SyncService(a, d, photoReader: (path) async {
      final f = await d.getFile(path);
      if (f == null) throw ApiError('Ảnh không còn trên máy', status: 0);
      return MultipartFile.fromBytes(f.$1, filename: f.$2);
    });
    final st = AppState._(a, d, s, HouseRepo(d, s, a), CachedTileProvider(d));
    a.onSessionExpired = st._expired;
    // Catalogs (streets, hamlets, settings) come with bootstrap → rebuild dependants when it changes.
    Object? lastBoot;
    s.addListener(() {
      if (!identical(lastBoot, s.bootstrap)) {
        lastBoot = s.bootstrap;
        st.notifyListeners();
      }
    });
    await st._restore();
    return st;
  }

  bool get loggedIn => me != null;
  Set<String> get perms => ((me?['permissions'] as List?) ?? const []).cast<String>().toSet();
  bool can(String p) => perms.contains(p);
  bool get canSurvey => can('house.create') || can('survey.task.execute');
  bool get canInstall => can('install.task.execute');
  bool get hasTasks => can('survey.task.execute') || can('install.task.execute');
  String get displayName => (me?['fullName'] as String?) ?? (me?['username'] as String?) ?? '';

  Future<void> _restore() async {
    final t = await db.get('theme');
    themeMode = t == 'dark' ? ThemeMode.dark : t == 'light' ? ThemeMode.light : ThemeMode.system;
    if (await api.hasSession()) {
      // Online: refresh the session; offline: keep working with the cached profile (DD-06).
      final refreshed = await api.refresh();
      if (refreshed) {
        try {
          me = await api.get<Map<String, dynamic>>('/me');
          await db.putJson('me', me!);
        } catch (_) {
          me = await db.getJson('me');
        }
      } else if (await api.hasSession()) {
        me = await db.getJson('me');
      }
      if (me != null) {
        await sync.start();
        await tasks.restore();
        unawaited(tasks.refresh());
        unawaited(probeBasemap());
      }
    }
    ready = true;
    notifyListeners();
  }

  Future<void> login(String u, String p) async {
    await api.login(u, p);
    me = await api.get<Map<String, dynamic>>('/me');
    final prev = await db.get('user');
    if (prev != null && prev != me!['id']) await db.wipe(); // another person on this device
    await db.put('user', me!['id'] as String);
    await db.putJson('me', me!);
    await sync.start();
    await tasks.restore();
    unawaited(tasks.refresh());
    unawaited(probeBasemap());
    notifyListeners();
  }

  void _expired() {
    if (me == null) return;
    me = null;
    notifyListeners();
  }

  /// DD-09: revoke on the server; optionally wipe local data (unsynced records are kept unless forced).
  Future<void> logout({bool wipe = false}) async {
    await api.logout();
    sync.stop();
    if (wipe) await db.wipe();
    me = null;
    notifyListeners();
  }

  Future<void> setTheme(ThemeMode m) async {
    themeMode = m;
    await db.put('theme', m == ThemeMode.dark ? 'dark' : m == ThemeMode.light ? 'light' : null);
    notifyListeners();
  }

  /// Street basemap from QT-09 settings; switches to the fallback when the primary server is unreachable.
  String basemapKey = 'osm';
  bool satellite = false;

  Future<void> probeBasemap() async {
    final primary = (repo.settings['streetBasemap'] as String?) ?? 'osm';
    final fallback = (repo.settings['fallbackBasemap'] as String?) ?? 'esri-street';
    final t = basemaps[primary];
    if (t == null) {
      basemapKey = fallback;
    } else {
      final bytes = await tiles.load(CachedTileProvider.urlFor(t.$1, 15, 25845, 15330));
      basemapKey = bytes == null ? fallback : primary;
    }
    notifyListeners();
  }

  (String, String, int) get basemap => basemaps[satellite ? ((repo.settings['satelliteBasemap'] as String?) ?? 'esri') : basemapKey] ?? basemaps['esri-street']!;

  void toggleSatellite() {
    satellite = !satellite;
    notifyListeners();
  }

  /// The public OSM tile servers forbid bulk downloading (tile usage policy) → offline packs use another source.
  String get downloadTemplate => basemapKey == 'osm' ? basemaps['esri-street']!.$1 : basemap.$1;

  String keyOf(String? s) => vnKey(s);
}
