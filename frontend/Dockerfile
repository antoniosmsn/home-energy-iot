# PWA compilada servida por Nginx, que termina HTTPS y enruta REST y WSS al backend (XVI-E). Contexto: raíz.
FROM node:22-alpine AS build
WORKDIR /src
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npx ng build

FROM nginx:stable-alpine
ENV HTTPS_PORT=443
COPY infrastructure/nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY infrastructure/nginx/seguridad.conf /etc/nginx/snippets/seguridad.conf
COPY --from=build /src/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80 443
HEALTHCHECK --interval=10s --timeout=5s --retries=6 CMD wget -q --spider --no-check-certificate https://127.0.0.1/ || exit 1
