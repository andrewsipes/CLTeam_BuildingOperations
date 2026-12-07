FROM scratch AS frontend-npm-cache
COPY package.json /package.json

FROM node:24-trixie-slim@sha256:4d00acb4bcc42c454c4eb801526f7ad7f772ea3bd4fd168c5cc2e384abcbb9d4 AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1

COPY package.json package-lock.json ./
ARG NPM_REGISTRY=https://packagefeedproxy.microsoft.io/npm/
ARG FRONTEND_NPM_OFFLINE=0
RUN --mount=type=bind,from=frontend-npm-cache,target=/locked-cache,readonly \
    if [ "$FRONTEND_NPM_OFFLINE" = "1" ]; then \
      test -d /locked-cache/content-v2 || { echo "Missing npm cache. Run scripts/build-frontend-offline.sh." >&2; exit 1; }; \
      mkdir -p /app/.npm-cache/_cacache && \
      cp -a /locked-cache/content-v2 /app/.npm-cache/_cacache/ && \
      npm ci --offline --cache=/app/.npm-cache --registry="$NPM_REGISTRY" --no-audit && \
      rm -rf /app/.npm-cache; \
    else \
      npm ci --registry="$NPM_REGISTRY" --no-audit; \
    fi

COPY . .
RUN npm run build && mkdir -p .next/standalone/.next/cache

FROM gcr.io/distroless/nodejs24-debian13:nonroot@sha256:205ca5a5517c7c6177471aa27774daa918e87e291796688877eded3b01e3f8b6 AS runtime
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=8080

COPY --from=build --chown=65532:65532 /app/.next/standalone ./
COPY --from=build --chown=65532:65532 /app/.next/static ./.next/static
COPY --from=build --chown=65532:65532 /app/public ./public
COPY --from=build --chown=65532:65532 /app/server.cjs /app/runtime-config.cjs ./

EXPOSE 8080
CMD ["server.cjs"]
