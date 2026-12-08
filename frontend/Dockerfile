# PWA compilada servida por Nginx, que termina HTTPS y enruta REST y WSS al backend (XVI-E). Contexto: raíz.
FROM node:22-alpine AS build
WORKDIR /src
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npx ng build

FROM nginx:stable-alpine
ENV HTTPS_PORT=443
# Un año para un dominio real; docker-compose.yml lo baja a 0 en localhost (ver .env.example).
ENV HSTS_MAX_AGE=31536000
COPY infrastructure/nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY infrastructure/nginx/seguridad.inc.template /etc/nginx/templates/seguridad.inc.template
COPY --from=build /src/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80 443
HEALTHCHECK --interval=10s --timeout=5s --retries=6 CMD wget -q --spider --no-check-certificate https://127.0.0.1/ || exit 1
