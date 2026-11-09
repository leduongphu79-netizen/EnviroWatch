# Context build la goc repo. Moi COPY la duong dan cu the (frontend-design §7.1).
FROM node:24.16.0-alpine3.24 AS build
WORKDIR /app

# Nguon duy nhat cho ca bundle (import.meta.env) lan connect-src cua CSP.
ARG VITE_API_BASE_URL=http://localhost:5000
RUN echo "$VITE_API_BASE_URL" | grep -Eq '^https?://[A-Za-z0-9.-]+(:[0-9]+)?$' || { echo "VITE_API_BASE_URL phai la mot origin"; exit 1; }

COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --ignore-scripts

COPY frontend/index.html frontend/vite.config.ts frontend/tsconfig.json ./
COPY frontend/src ./src
COPY frontend/nginx/default.conf frontend/nginx/security-headers.conf ./nginx/
RUN npm run build
RUN sed "s|__API_ORIGIN__|${VITE_API_BASE_URL}|g" nginx/security-headers.conf > nginx/security-headers.rendered.conf

FROM nginxinc/nginx-unprivileged:1.30.6-alpine3.24 AS runtime
COPY --from=build /app/nginx/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/nginx/security-headers.rendered.conf /etc/nginx/security-headers.conf
COPY --from=build /app/dist /usr/share/nginx/html
USER 101
EXPOSE 8080
