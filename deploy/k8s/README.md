# Kubernetes deployment

The manifests in this directory deploy MongoDB and RabbitMQ with persistent
volume claims, the API/realtime/worker services with two replicas each, and an
nginx gateway serving `web/` and proxying `/api`, `/docs`, `/openapi`, and
WebSocket connections under `/hubs`.

## Build images

Run these commands from the repository root. Make sure the resulting images are
available to every Kubernetes node (for example, load them into Minikube or
Kind, or push them to a registry and update the image names in the manifests).

```powershell
docker build -f src\Quiz.Api\Dockerfile -t quiz/api:dev .
docker build -f src\Quiz.Realtime\Dockerfile -t quiz/realtime:dev .
docker build -f src\Quiz.Worker\Dockerfile -t quiz/worker:dev .
docker build -f deploy\rabbitmq\Dockerfile -t quiz/rabbitmq:dev .
docker build -f deploy\k8s\gateway.Dockerfile -t quiz/gateway:dev .
```

For Minikube, build inside its Docker daemon (`minikube docker-env`) or load
the images with `minikube image load`. For Kind, use `kind load docker-image`.

## Configure and deploy

1. Replace the development placeholders in `secret.yaml`. `jwt-key` must be at
   least 32 bytes; use unique, strong RabbitMQ credentials and a random JWT key.
   Do not use the checked-in placeholder values in a shared or production
   cluster. Kubernetes Secrets are base64-encoded by default, not encrypted at
   rest unless the cluster is configured for encryption.
2. Ensure the cluster has a default StorageClass capable of provisioning
   `ReadWriteOnce` volumes.
3. Build the application images, load them into Minikube, and apply the manifests:

   ```powershell
   make k8s-up
   kubectl -n quiz get pods,pvc,services
   ```

The script targets the `minikube` profile by default. Set `MINIKUBE_PROFILE` to
use a different profile. `make k8s-down` deletes the `quiz` namespace, including
its PVCs and stored data.

The gateway Service is internal (`ClusterIP`). For local access, forward it:

```powershell
kubectl -n quiz port-forward service/gateway 8080:80
```

Then open `http://localhost:8080`. The API docs are available at
`http://localhost:8080/docs`.

## Observability

Jaeger accepts OTLP over gRPC at `jaeger:4317`; that endpoint and protocol are
available to the application pods through `quiz-config`. Prometheus scrapes
the Worker and Realtime replicas, Jaeger's own metrics, and its own metrics.
Open Jaeger at `http://localhost:16686` and Prometheus at
`http://localhost:9090` with:

```powershell
kubectl -n quiz port-forward service/jaeger 16686:16686
kubectl -n quiz port-forward service/prometheus 9090:9090
```

The current .NET services do not register an OpenTelemetry SDK/exporter, so
setting `OTEL_EXPORTER_OTLP_ENDPOINT` alone does not emit application traces.
Jaeger uses in-memory trace storage; traces are lost if its pod restarts.

MongoDB and RabbitMQ run as single StatefulSet replicas: their PVCs preserve
data, but they are not highly available. The realtime service is configured
with two replicas as requested; its current SignalR implementation has no
backplane, so events are broadcast only to clients connected to the same
realtime pod. Add a SignalR backplane before relying on cross-replica live
broadcasting in production.
