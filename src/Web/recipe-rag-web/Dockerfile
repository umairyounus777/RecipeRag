FROM node:22-alpine AS build
WORKDIR /app
COPY package*.json ./
RUN npm install
COPY . .
RUN npm run build

FROM nginx:alpine
COPY --from=build /app/dist/recipe-rag-web/browser /usr/share/nginx/html
COPY nginx.conf.template /etc/nginx/nginx.conf.template
COPY docker-entrypoint.sh /usr/local/bin/recipe-entrypoint.sh
RUN chmod +x /usr/local/bin/recipe-entrypoint.sh
ENTRYPOINT ["/usr/local/bin/recipe-entrypoint.sh"]
CMD ["nginx", "-g", "daemon off;"]
EXPOSE 80
