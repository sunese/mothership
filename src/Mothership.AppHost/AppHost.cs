var builder = DistributedApplication.CreateBuilder(args);

builder.AddDockerComposeEnvironment("env");

var blobStoreRootPath = builder.AddParameter("blobstore-root-path", "/tmp/mothership/blobstore");

var kafka = builder.AddKafka("kafka")
    .WithDataVolume()
    .WithKafkaUI();

// One-shot topic creation. Same image and script as Compose. Uses the broker's internal
// listener, which is the one reachable from another container.
var kafkaInit = builder.AddContainer("kafka-init", "apache/kafka", "4.2.2")
    .WithBindMount("../../deploy/kafka-init", "/kafka-init", isReadOnly: true)
    .WithEntrypoint("/bin/bash")
    .WithArgs("/kafka-init/create-topics.sh")
    .WithEnvironment("ConnectionStrings__kafka", kafka.Resource.InternalEndpoint.Property(EndpointProperty.HostAndPort))
    .WaitFor(kafka);

var collector = builder.AddProject<Projects.Mothership_Collector>("collector")
    .WithEnvironment("Imap__UseTls", "false")
    .WithEnvironment("BlobStore__RootPath", blobStoreRootPath)
    .WithReference(kafka)
    .WaitForCompletion(kafkaInit);

if (builder.ExecutionContext.IsRunMode)
{
    var greenMail = builder.AddContainer("greenmail", "greenmail/standalone", "2.1.15")
    .WithEnvironment("GREENMAIL_OPTS", "-Dgreenmail.setup.test.all -Dgreenmail.hostname=0.0.0.0 -Dgreenmail.auth.disabled -Dgreenmail.preload.dir=/greenmail-preload")
    .WithBindMount("../../dev/greenmail-data", "/greenmail-preload", isReadOnly: true)
    .WithEndpoint(targetPort: 3143, name: "imap", scheme: "tcp"); // greenmail.setup.test.all: plain IMAP on 3143

    var greenMailImap = greenMail.GetEndpoint("imap");

    collector
        .WithEnvironment("Imap__Host", greenMailImap.Property(EndpointProperty.Host))
        .WithEnvironment("Imap__Port", greenMailImap.Property(EndpointProperty.Port))
        .WaitFor(greenMail);
}
else
{
    var imapHost = builder.AddParameter("imap-host");
    var imapPort = builder.AddParameter("imap-port");
    collector
        .WithEnvironment("Imap__Host", imapHost)
        .WithEnvironment("Imap__Port", imapPort);
}

var summarizer = builder.AddProject<Projects.Mothership_Summarizer>("summarizer")
    .WithReference(kafka)
    .WaitForCompletion(kafkaInit);

// No Kafka, IMAP or LLM: it only needs the blob store directory.
var blobSweeper = builder.AddProject<Projects.Mothership_BlobSweeper>("blob-sweeper");

var digest = builder.AddExecutable("digest-templ", "go", "../Mothership.DigestProjector",
        "tool", "templ", "generate", "--watch",
        "--proxy=http://localhost:8080",
        "--cmd=go run .", "--open-browser=false",
        // Default pattern plus the Tailwind output, so CSS rebuilds trigger a browser reload.
        "--watch-pattern=(.+\\.go$)|(.+\\.templ$)|(.+_templ\\.txt$)|(.+static/css/app\\.css$)")
    .WithEnvironment("DEV", "1")
    .WithEnvironment("ADDR", "localhost:8080")
    .WithHttpEndpoint(port: 7331, name: "http", isProxied: false)
    .WithReference(kafka)
    .WaitForCompletion(kafkaInit);

var digestCss = builder.AddExecutable("digest-css", "tailwindcss", "../Mothership.DigestProjector",
    "-i", "assets/app.css", "-o", "static/css/app.css", "--watch=always");

var notifier = builder.AddProject<Projects.Mothership_Notifier>("notifier")
    .WithReference(kafka)
    .WaitForCompletion(kafkaInit);

builder.Build().Run();
