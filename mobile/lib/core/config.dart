/// Build-time configuration (DD-10 flavors pass these with --dart-define, see tools/build_flavor.ps1).
class AppConfig {
  /// API origin, e.g. https://blueaddress.example.vn (no trailing slash). Web build defaults to same origin.
  static const apiUrl = String.fromEnvironment('API_URL', defaultValue: 'http://10.0.2.2:5080');
  static const unitName = String.fromEnvironment('UNIT_NAME', defaultValue: 'UBND Phường Tân An');
  static const appName = String.fromEnvironment('APP_NAME', defaultValue: 'BlueAddress Hiện trường');
}
