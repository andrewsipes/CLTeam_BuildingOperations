FROM scratch AS frontend-npm-cache
COPY package.json /package.json

FROM node:24-trixie-slim@sha256:4d00acb4bcc42c454c4eb801526f7ad7f772ea3bd4fd168c5cc2e384abcbb9d4 AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1

COPY package.json package-lock.json ./
ARG NPM_REGISTRY=https://registry.npmjs.org/
ARG FRONTEND_NPM_OFFLINE=0
RUN --mount=type=bind,from=frontend-npm-cache,target=/locked-cache,readonly \
    if [ "$FRONTEND_NPM_OFFLINE" = "1" ]; then \
      test -d /locked-cache/content-v2 || { echo "Missing npm cache. Run scripts/build-frontend-offline.sh." >&2; exit 1; }; \
      mkdir -p /tmp/frontend-npm/_cacache && \
      cp -a /locked-cache/content-v2 /tmp/frontend-npm/_cacache/ && \
      npm ci --offline --cache=/tmp/frontend-npm --registry="$NPM_REGISTRY" --no-audit && \
      rm -rf /tmp/frontend-npm; \
    else \
      npm ci --registry="$NPM_REGISTRY" --no-audit; \
    fi

COPY . .
RUN npm run build && mkdir -p .next/standalone/.next/cache

FROM gcr.io/distroless/nodejs24-debian13:nonroot@sha256:675c532423b908f9e56f9d60a4e62309b63cd2a3175acb90a46b96f7ee68e121 AS runtime
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=8080

COPY --from=build --chown=65532:65532 /app/.next/standalone ./
COPY --from=build --chown=65532:65532 /app/.next/static ./.next/static
COPY --from=build --chown=65532:65532 /app/public ./public

EXPOSE 8080
CMD ["server.js"]
