# Cổng tra cứu công khai (base /tra-cuu/) — no admin code in this image.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build

FROM nginx:1.27-alpine
COPY --from=build /app/dist /usr/share/nginx/html/tra-cuu
COPY nginx.portal.conf /etc/nginx/conf.d/default.conf
EXPOSE 80
