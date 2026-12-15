import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:provider/provider.dart';

import 'core/app_state.dart';
import 'core/config.dart';
import 'screens/home_shell.dart';
import 'screens/login_screen.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await initializeDateFormatting('vi');
  final state = await AppState.create();
  runApp(ChangeNotifierProvider.value(value: state, child: const BlueAddressApp()));
}

/// Outdoor use (spec §12): big touch targets, high contrast, Vietnamese, light/dark.
ThemeData buildTheme(Brightness b) {
  final scheme = ColorScheme.fromSeed(seedColor: const Color(0xFF0B5CAB), brightness: b);
  return ThemeData(
    useMaterial3: true,
    colorScheme: scheme,
    visualDensity: VisualDensity.standard,
    materialTapTargetSize: MaterialTapTargetSize.padded,
    textTheme: Typography.material2021(platform: TargetPlatform.android).black.apply(
          bodyColor: b == Brightness.dark ? Colors.white : const Color(0xFF111111),
          displayColor: b == Brightness.dark ? Colors.white : const Color(0xFF111111),
        ),
    filledButtonTheme: FilledButtonThemeData(style: FilledButton.styleFrom(minimumSize: const Size(64, 52), textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600))),
    outlinedButtonTheme: OutlinedButtonThemeData(style: OutlinedButton.styleFrom(minimumSize: const Size(64, 52), textStyle: const TextStyle(fontSize: 16))),
    inputDecorationTheme: const InputDecorationTheme(border: OutlineInputBorder(), isDense: false),
    listTileTheme: const ListTileThemeData(minVerticalPadding: 10),
  );
}

class BlueAddressApp extends StatelessWidget {
  const BlueAddressApp({super.key});

  @override
  Widget build(BuildContext context) {
    final s = context.watch<AppState>();
    return MaterialApp(
      title: AppConfig.appName,
      debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light),
      darkTheme: buildTheme(Brightness.dark),
      themeMode: s.themeMode,
      locale: const Locale('vi'),
      supportedLocales: const [Locale('vi')],
      localizationsDelegates: const [GlobalMaterialLocalizations.delegate, GlobalWidgetsLocalizations.delegate, GlobalCupertinoLocalizations.delegate],
      home: !s.ready
          ? const Scaffold(body: Center(child: CircularProgressIndicator()))
          : s.loggedIn
              ? const HomeShell()
              : const LoginScreen(),
    );
  }
}
