FROM scratch AS frontend-npm-cache
COPY package.json /package.json

FROM node:24.23.0-alpine3.25@sha256:c20202e30389495313c0525dea9595a486ff2b09dda6bdf40bf95706e2498a54 AS node-base

FROM node-base AS build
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

FROM node-base AS runtime-rootfs
# Retain the existing CA bundle before removing its package-manager dependency.
RUN --mount=type=bind,source=prepare-runtime.cjs,target=/prepare-runtime.cjs,readonly \
    apk add --no-network ca-certificates-bundle \
    && mkdir -p /nodejs/bin /home/nonroot \
    && ln -s /usr/local/bin/node /nodejs/bin/node \
    && chown 65532:65532 /home/nonroot \
    && rm -rf /usr/local/lib/node_modules/npm /usr/local/lib/node_modules/corepack /opt/yarn-v1.22.22 /usr/local/include/node \
    && rm -f /usr/local/bin/npm /usr/local/bin/npx /usr/local/bin/yarn /usr/local/bin/yarnpkg /usr/local/bin/corepack /usr/local/bin/pnpm /usr/local/bin/pnpx /usr/local/bin/docker-entrypoint.sh \
    && apk del --no-network --purge apk-tools alpine-baselayout busybox busybox-binsh \
    && /usr/local/bin/node /prepare-runtime.cjs

# Copy the cleaned filesystem, not layers containing removed build tooling.
FROM scratch AS runtime
COPY --from=runtime-rootfs / /
ARG DELIVERY_BUILD_ID
ENV DELIVERY_BUILD_ID=${DELIVERY_BUILD_ID}
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=8090 \
    HOME=/home/nonroot

COPY --from=build --chown=65532:65532 /app/.next/standalone ./
COPY --from=build --chown=65532:65532 /app/.next/static ./.next/static
COPY --from=build --chown=65532:65532 /app/public ./public
COPY --from=build --chown=65532:65532 /app/server.cjs /app/runtime-config.cjs /app/http-errors.cjs ./

EXPOSE 8090
USER 65532:65532
ENTRYPOINT ["/nodejs/bin/node"]
CMD ["server.cjs"]
