using EventBus.Factory;
using EventBus.RabbitMQ;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

// Puts dead-lettered RabbitMQ messages back into the queue they failed in, with a fresh
// set of retries. Fix the cause first: a message that still fails comes straight back.
//
//   dotnet run --project tools/Velora.DlqReplay -- OrderService.OrderPaymentSuccess [max]
//
// The broker is configured with the same EventBus__* variables the services use.
if (args.Length is 0 or > 2 || (args.Length == 2 && !uint.TryParse(args[1], out _)))
{
    Console.Error.WriteLine("Usage: Velora.DlqReplay <queue> [max messages]");
    return 2;
}

var queueName = args[0];
var max = args.Length == 2 ? uint.Parse(args[1]) : uint.MaxValue;

var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
var busConfig = VeloraEventBusRegistration.BuildConfig(configuration, "DlqReplay");

if (busConfig.Connection is not IConnectionFactory factory)
{
    Console.Error.WriteLine("Only RabbitMQ is supported. Azure Service Bus has its own replay in the portal's Service Bus Explorer.");
    return 2;
}

try
{
    var moved = DeadLetterReplayer.Replay(factory, queueName, max);
    Console.WriteLine($"{moved} message(s) moved from {RabbitMQTopology.DeadLetterQueue(queueName)} to {queueName}.");
    return 0;
}
catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
{
    Console.Error.WriteLine($"Queue '{queueName}' or its dead-letter queue does not exist.");
    return 1;
}
