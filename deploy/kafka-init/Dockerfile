# Build context is this folder. The image runs create-topics.sh once and exits.
FROM apache/kafka:4.2.2
COPY create-topics.sh /kafka-init/create-topics.sh
ENTRYPOINT ["/bin/bash", "/kafka-init/create-topics.sh"]
