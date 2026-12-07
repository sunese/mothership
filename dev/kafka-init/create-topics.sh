#!/usr/bin/env bash
# Creates Mothership's Kafka topics and sets their configuration. Safe to run repeatedly:
# existing topics are kept and their configuration is set again.
# Runs in the apache/kafka image. Reads the bootstrap servers from ConnectionStrings__kafka.
# deploy/compose.yaml holds a copy of this script; change both.
set -euo pipefail

bootstrap="${ConnectionStrings__kafka:?ConnectionStrings__kafka is required}"
bin=/opt/kafka/bin

create_topic() {
  local topic="$1" configs="$2"
  "$bin/kafka-topics.sh" --bootstrap-server "$bootstrap" --create --if-not-exists \
    --topic "$topic" --partitions 1 --replication-factor 1
  "$bin/kafka-configs.sh" --bootstrap-server "$bootstrap" --alter \
    --entity-type topics --entity-name "$topic" --add-config "$configs"
}

create_topic mail.events "retention.ms=-1,retention.bytes=-1"
create_topic mail.events.dead-letter "retention.ms=-1,retention.bytes=-1"
create_topic mail.collector-state "cleanup.policy=compact"
