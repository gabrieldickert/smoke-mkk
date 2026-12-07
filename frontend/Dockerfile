# Nuxt SSR (docs/PLAN.md §4.3 Rebuild, §4.4). The build stage compiles .output; the runtime stage
# carries only .output (Nitro bundles its server dependencies) and reads NUXT_UMBRACO_URL and
# NUXT_DELIVERY_API_KEY at start, so the key is never baked into an image layer.
FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
# --ignore-scripts: postinstall (nuxi prepare) needs the sources; `nuxi build` prepares itself.
RUN npm ci --ignore-scripts
COPY . .
RUN npm run build

FROM node:24-alpine
WORKDIR /app
ENV NODE_ENV=production PORT=3000
COPY --from=build /app/.output ./.output
USER node
EXPOSE 3000
CMD ["node", ".output/server/index.mjs"]
