.PHONY: help env up down logs build test test-unit test-integration restart clean k8s-up k8s-down

help:            ## Показать команды
	@grep -E '^[a-z-]+:.*##' $(MAKEFILE_LIST) | awk -F':.*## ' '{printf "  %-10s %s\n", $$1, $$2}'

env:             ## Создать .env из примера, если его нет
	@test -f .env || (cp .env.example .env && echo ".env created from .env.example")

up: env          ## Собрать и поднять всё в docker compose
	docker compose up -d --build

down:            ## Остановить
	docker compose down

clean:           ## Остановить и удалить данные (volumes)
	docker compose down -v

logs:            ## Логи сервисов
	docker compose logs -f api worker realtime

build:           ## Собрать решение
	dotnet build

test: test-unit test-integration ## Прогнать unit- и интеграционные тесты

test-unit:       ## Прогнать unit-тесты
	dotnet test tests/Quiz.UnitTests/Quiz.UnitTests.csproj

test-integration: ## Прогнать интеграционные тесты (требуется Docker)
	docker build -f deploy/rabbitmq/Dockerfile -t quiz/rabbitmq:integration .
	dotnet test tests/Quiz.IntegrationTests/Quiz.IntegrationTests.csproj

infra: env       ## Поднять только Mongo + RabbitMQ (для запуска сервисов из IDE)
	docker compose up -d mongo rabbitmq

k8s-up:          ## Собрать образы и развернуть приложение в Minikube
	bash deploy/k8s/deploy.sh up

k8s-down:        ## Удалить namespace quiz вместе с PVC и данными
	bash deploy/k8s/deploy.sh down
