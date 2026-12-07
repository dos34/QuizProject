#!/usr/bin/env bash
set -euo pipefail

: "${YC_REGISTRY_ID:?Set YC_REGISTRY_ID in repository Actions variables}"
: "${YC_CI_SERVICE_ACCOUNT_ID:?Set YC_CI_SERVICE_ACCOUNT_ID in repository Actions variables}"

oidc_token="$(curl -fsS --get \
  --header "Authorization: Bearer $ACTIONS_ID_TOKEN_REQUEST_TOKEN" \
  --data-urlencode "audience=https://github.com/$GITHUB_REPOSITORY_OWNER" \
  "$ACTIONS_ID_TOKEN_REQUEST_URL" | jq -er '.value')"

iam_token="$(curl -fsS \
  --data-urlencode 'grant_type=urn:ietf:params:oauth:grant-type:token-exchange' \
  --data-urlencode 'requested_token_type=urn:ietf:params:oauth:token-type:access_token' \
  --data-urlencode "audience=$YC_CI_SERVICE_ACCOUNT_ID" \
  --data-urlencode "subject_token=$oidc_token" \
  --data-urlencode 'subject_token_type=urn:ietf:params:oauth:token-type:id_token' \
  https://auth.yandex.cloud/oauth/token | jq -er '.access_token')"

echo "::add-mask::$iam_token"
printf '%s\n' "$iam_token" | docker login cr.yandex --username iam --password-stdin
