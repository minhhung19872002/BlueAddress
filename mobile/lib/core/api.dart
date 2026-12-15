import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'config.dart';

/// Thrown for API errors with the server's Vietnamese ProblemDetails message.
class ApiError implements Exception {
  ApiError(this.message, {this.status, this.code, this.data});
  final String message;
  final int? status;
  final String? code;
  final Map<String, dynamic>? data;
  bool get isNetwork => status == null;
  bool get isConflict => status == 409 && code == 'CONCURRENCY_CONFLICT';
  @override
  String toString() => message;
}

ApiError toApiError(Object e) {
  if (e is ApiError) return e;
  if (e is DioException) {
    final r = e.response;
    if (r == null) return ApiError('Không kết nối được máy chủ. Dữ liệu được lưu trên máy và sẽ đồng bộ khi có mạng.');
    final d = r.data is Map ? Map<String, dynamic>.from(r.data as Map) : null;
    final msg = d?['detail'] ?? d?['title'] ?? 'Lỗi máy chủ (${r.statusCode})';
    return ApiError(msg.toString(), status: r.statusCode, code: d?['code']?.toString(), data: d);
  }
  return ApiError(e.toString());
}

/// DD-01: access token in memory, refresh token in secure storage (Keystore on Android). 401 → one refresh + retry.
class Api {
  Api({String? baseUrl, FlutterSecureStorage? storage})
      : storage = storage ?? const FlutterSecureStorage(),
        dio = Dio(BaseOptions(
          baseUrl: '${baseUrl ?? (kIsWeb && AppConfig.apiUrl.isEmpty ? '' : AppConfig.apiUrl)}/api/v1',
          connectTimeout: const Duration(seconds: 10),
          receiveTimeout: const Duration(seconds: 60),
          headers: {'X-BA-Client': 'mobile'},
        )) {
    dio.interceptors.add(QueuedInterceptorsWrapper(
      onRequest: (o, h) {
        if (accessToken != null) o.headers['Authorization'] = 'Bearer $accessToken';
        h.next(o);
      },
      onError: (e, h) async {
        final path = e.requestOptions.path;
        if (e.response?.statusCode == 401 && !path.contains('/auth/') && e.requestOptions.extra['retried'] != true) {
          if (await refresh()) {
            final o = e.requestOptions..extra['retried'] = true;
            o.headers['Authorization'] = 'Bearer $accessToken';
            try {
              return h.resolve(await dio.fetch(o));
            } on DioException catch (e2) {
              return h.next(e2);
            }
          }
          onSessionExpired?.call();
        }
        h.next(e);
      },
    ));
  }

  final Dio dio;
  final FlutterSecureStorage storage;
  String? accessToken;
  VoidCallback? onSessionExpired;
  static const _rtKey = 'ba_refresh_token';

  Future<bool> hasSession() async => (await storage.read(key: _rtKey)) != null;

  Future<void> login(String username, String password) async {
    try {
      final r = await dio.post('/auth/login', queryParameters: {'client': 'mobile'}, data: {'username': username, 'password': password, 'device': 'BlueAddress mobile'});
      await _store(r.data as Map);
    } catch (e) {
      throw toApiError(e);
    }
  }

  Completer<bool>? _refreshing;
  Future<bool> refresh() async {
    if (_refreshing != null) return _refreshing!.future;
    final c = _refreshing = Completer<bool>();
    try {
      final rt = await storage.read(key: _rtKey);
      if (rt == null) {
        c.complete(false);
      } else {
        final r = await Dio(BaseOptions(baseUrl: dio.options.baseUrl, headers: {'X-BA-Client': 'mobile'}))
            .post('/auth/refresh', queryParameters: {'client': 'mobile'}, data: {'refreshToken': rt});
        await _store(r.data as Map);
        c.complete(true);
      }
    } on DioException catch (e) {
      // Only drop the session when the server rejected the token; keep it when offline.
      if (e.response?.statusCode == 401 || e.response?.statusCode == 403) await storage.delete(key: _rtKey);
      c.complete(false);
    } catch (_) {
      c.complete(false);
    } finally {
      _refreshing = null;
    }
    return c.future;
  }

  Future<void> _store(Map data) async {
    accessToken = data['accessToken'] as String?;
    final rt = data['refreshToken'] as String?;
    if (rt != null) await storage.write(key: _rtKey, value: rt);
  }

  /// DD-09: revoke the session on the server (best effort) and forget tokens.
  Future<void> logout() async {
    final rt = await storage.read(key: _rtKey);
    try {
      if (rt != null) await dio.post('/auth/logout', data: {'refreshToken': rt});
    } catch (_) {}
    accessToken = null;
    await storage.delete(key: _rtKey);
  }

  Future<T> get<T>(String path, {Map<String, dynamic>? query}) async {
    try {
      return (await dio.get(path, queryParameters: query)).data as T;
    } catch (e) {
      throw toApiError(e);
    }
  }

  Future<T> post<T>(String path, {Object? data, Map<String, String>? headers}) async {
    try {
      return (await dio.post(path, data: data, options: Options(headers: headers))).data as T;
    } catch (e) {
      throw toApiError(e);
    }
  }

  Future<T> put<T>(String path, {Object? data}) async {
    try {
      return (await dio.put(path, data: data)).data as T;
    } catch (e) {
      throw toApiError(e);
    }
  }

  /// Health probe used to confirm connectivity (DD-06).
  Future<bool> ping() async {
    try {
      final base = dio.options.baseUrl.replaceFirst(RegExp(r'/api/v1$'), '');
      final r = await Dio(BaseOptions(connectTimeout: const Duration(seconds: 4), receiveTimeout: const Duration(seconds: 4))).get('$base/health');
      return r.statusCode == 200;
    } catch (_) {
      return false;
    }
  }
}
