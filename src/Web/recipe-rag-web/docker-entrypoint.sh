#!/bin/sh
set -eu

envsubst '${API_PROXY_URL}' < /etc/nginx/nginx.conf.template > /etc/nginx/conf.d/default.conf
exec /docker-entrypoint.sh "$@"
