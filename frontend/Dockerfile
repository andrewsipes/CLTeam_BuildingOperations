FROM node:26.13.1-alpine3.24@sha256:6bd9ab43c0ec0190ca7b2d193906cb8b7edf6e7f4afa43ddeccd6452710bffb5 AS build
WORKDIR /app
COPY package.json package-lock.json ./
ARG NPM_REGISTRY=https://packagefeedproxy.microsoft.io/npm/
RUN npm ci --registry="$NPM_REGISTRY" --no-audit --fund=false
COPY . .
ENV INLINE_RUNTIME_CHUNK=false
RUN npm run build

FROM node:26.13.1-alpine3.24@sha256:6bd9ab43c0ec0190ca7b2d193906cb8b7edf6e7f4afa43ddeccd6452710bffb5 AS production
# The runtime host uses Node built-ins; npm is needed only in the build stage.
RUN rm -rf /usr/local/lib/node_modules/npm \
    && rm -f /usr/local/bin/npm /usr/local/bin/npx
ENV NODE_ENV=production PORT=8080
WORKDIR /app
COPY --from=build --chown=node:node /app/build ./build
COPY --chown=node:node server.cjs ./
USER node
EXPOSE 8080
CMD ["node", "server.cjs"]
