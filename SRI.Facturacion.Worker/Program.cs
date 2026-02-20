using SRI.Facturacion.Worker;
using SRI.Facturacion.Worker.Services; // Ajusta a tu namespace

IHost host = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options =>
    {
        options.ServiceName = "ServicioFacturacionSRI";
    })
    .ConfigureServices((hostContext, services) =>
    {
        // Inyectamos la cadena de conexión para que esté disponible en todo el programa
        string connectionString = hostContext.Configuration.GetConnectionString("DefaultConnection");
        services.AddSingleton<SRIService>(); // <--- AÑADE ESTA LÍNEA
        // Registramos el Worker
        services.AddHostedService<Worker>();
    })
    .Build();

await host.RunAsync();