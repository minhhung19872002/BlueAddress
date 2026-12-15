# DD (Web PWA cho iOS/trình duyệt) — Flutter web build served at /app/ (same origin as the API).
FROM ghcr.io/cirruslabs/flutter:3.47.2 AS build
WORKDIR /app
COPY pubspec.yaml pubspec.lock ./
RUN flutter pub get
COPY . .
ARG UNIT_NAME="UBND Phường Tân An"
ARG APP_NAME="BlueAddress Hiện trường"
RUN flutter build web --release --base-href /app/ --no-web-resources-cdn \
    --dart-define=API_URL= --dart-define="UNIT_NAME=${UNIT_NAME}" --dart-define="APP_NAME=${APP_NAME}"

FROM nginx:1.27-alpine
COPY --from=build /app/build/web /usr/share/nginx/html/app
COPY nginx.app.conf /etc/nginx/conf.d/default.conf
EXPOSE 80
