#!/usr/bin/env bash
set -Eeuo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd -- "$SCRIPT_DIR/../.." && pwd)"
K8S_DIR="$SCRIPT_DIR"
MINIKUBE_PROFILE="${MINIKUBE_PROFILE:-minikube}"
ACTION="${1:-up}"

usage() {
  echo "Usage: $0 [up|down]" >&2
  echo "Set MINIKUBE_PROFILE to target a non-default Minikube profile." >&2
}

if [[ "$ACTION" != "up" && "$ACTION" != "down" ]]; then
  usage
  exit 2
fi

required_commands=(minikube kubectl)
if [[ "$ACTION" == "up" ]]; then
  required_commands+=(docker)
fi

for command in "${required_commands[@]}"; do
  if ! command -v "$command" >/dev/null 2>&1; then
    echo "Required command not found: $command" >&2
    exit 1
  fi
done

if ! minikube -p "$MINIKUBE_PROFILE" status >/dev/null; then
  echo "Minikube profile '$MINIKUBE_PROFILE' is not running. Start it with: minikube start -p $MINIKUBE_PROFILE" >&2
  exit 1
fi

if ! kubectl --context "$MINIKUBE_PROFILE" cluster-info >/dev/null 2>&1; then
  echo "Cannot access Kubernetes context '$MINIKUBE_PROFILE'." >&2
  exit 1
fi

if [[ "$ACTION" == "down" ]]; then
  kubectl --context "$MINIKUBE_PROFILE" delete -k "$K8S_DIR" --ignore-not-found=true
  exit 0
fi

cd "$REPO_ROOT"

build_and_load() {
  local dockerfile="$1"
  local image="$2"

  echo "Building $image"
  docker build -f "$dockerfile" -t "$image" .
  echo "Loading $image into Minikube profile '$MINIKUBE_PROFILE'"
  minikube -p "$MINIKUBE_PROFILE" image load "$image"
}

build_and_load src/Quiz.Api/Dockerfile quiz/api:dev
build_and_load src/Quiz.Realtime/Dockerfile quiz/realtime:dev
build_and_load src/Quiz.Worker/Dockerfile quiz/worker:dev
build_and_load deploy/rabbitmq/Dockerfile quiz/rabbitmq:dev
build_and_load deploy/k8s/gateway.Dockerfile quiz/gateway:dev

kubectl --context "$MINIKUBE_PROFILE" apply -k "$K8S_DIR"
