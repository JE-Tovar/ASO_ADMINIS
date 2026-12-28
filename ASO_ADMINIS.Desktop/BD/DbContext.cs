using System.Reflection;
using System.Threading;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.BD;

public class AsoAdminisDbContext : DbContext
{
    // ---- Armazón: organización y seguridad ----
    public DbSet<Organizacion> Organizaciones { get; set; }
    public DbSet<Usuario> Usuarios { get; set; }
    public DbSet<PermisoUsuario> PermisosUsuario { get; set; }
    public DbSet<PeticionCambio> PeticionesCambio { get; set; }

    // ---- Ventas ----
    public DbSet<TasaCambio> TasasCambio { get; set; }
    public DbSet<Venta> Ventas { get; set; }
    public DbSet<OriginalFiscal> OriginalesFiscales { get; set; }
    public DbSet<RecetaVenta> RecetasVenta { get; set; }
    public DbSet<Cliente> Clientes { get; set; }
    public DbSet<RetencionIvaRecibida> RetencionesIva { get; set; }
    public DbSet<CierreZ> CierresZ { get; set; }
    public DbSet<Caja> Cajas { get; set; }
    public DbSet<Turno> Turnos { get; set; }
    public DbSet<RangoContingencia> RangosContingencia { get; set; }

    // ---- Bitácora (solo se agrega) ----
    public DbSet<RegistroAuditoria> RegistrosAuditoria { get; set; }

    // ---- Historial de respaldos (de la base entera, sin organización) ----
    public DbSet<RegistroRespaldo> Respaldos { get; set; }

    // ---- Plantilla de ejemplo: Finanzas · Cuentas por Pagar y Banco ----
    public DbSet<Proveedor> Proveedores { get; set; }
    public DbSet<FacturaProveedor> FacturasProveedor { get; set; }
    public DbSet<CuentaPorCobrar> CuentasPorCobrar { get; set; }
    public DbSet<CobroCliente> CobrosCliente { get; set; }
    public DbSet<MovimientoCuentaPorCobrar> MovimientosCuentaPorCobrar { get; set; }
    public DbSet<CargoCliente> CargosCliente { get; set; }
    public DbSet<RetencionIslrRecibida> RetencionesIslr { get; set; }
    public DbSet<CuentaBancaria> CuentasBancarias { get; set; }
    public DbSet<MovimientoBanco> MovimientosBanco { get; set; }
    public DbSet<EntregaEfectivo> EntregasEfectivo { get; set; }
    public DbSet<IngresoTesoreria> IngresosTesoreria { get; set; }
    public DbSet<AsignacionTurnoPunto> AsignacionesTurnoPunto { get; set; }
    public DbSet<GastoVario> GastosVarios { get; set; }
    public DbSet<ConceptoGastoFijo> ConceptosGastosFijos { get; set; }

    // ---- Inventario: almacén, entradas y salidas ----
    public DbSet<Articulo> Articulos { get; set; }
    public DbSet<EntradaInventario> EntradasInventario { get; set; }
    public DbSet<SalidaInventario> SalidasInventario { get; set; }

    /// <summary>
    /// Organización sobre la que trabaja ESTE contexto. Se toma del ámbito al construirlo y no
    /// cambia después: cada método de las fuentes Sql abre su propio contexto, así que un cambio
    /// de organización se refleja en la siguiente consulta sin invalidar nada.
    ///
    /// Es un campo de instancia y no una lectura directa de <see cref="Ambito"/> dentro del filtro
    /// porque EF parametriza el acceso al campo — el modelo se compila una sola vez y el valor
    /// viaja como parámetro de la consulta.
    /// </summary>
    private readonly int? _organizacionId;

    public AsoAdminisDbContext() => _organizacionId = Ambito.OrganizacionId;

    /// <summary>
    /// Contra otra base que la configurada. Solo para <see cref="Esquema"/> y sus pruebas, que
    /// necesitan varias bases a la vez y <c>AppConfig</c> lee la cadena una sola vez.
    /// </summary>
    internal AsoAdminisDbContext(string cadenaConexion) : this() => _cadenaConexion = cadenaConexion;

    private readonly string? _cadenaConexion;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            // La cadena de conexión vive en appsettings.json / appsettings.local.json,
            // no en el código. Cada máquina configura la suya sin tocar el repo.
            optionsBuilder.UseSqlServer(_cadenaConexion ?? AppConfig.ConnectionString);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ---- Organización y seguridad ----

        modelBuilder.Entity<Organizacion>(entity =>
        {
            entity.Property(o => o.ClaveVentasHash).HasMaxLength(120);
            entity.Property(o => o.ClaveVentasSalt).HasMaxLength(60);
            entity.HasKey(o => o.Id);
            entity.Property(o => o.Codigo).IsRequired().HasMaxLength(20);
            entity.Property(o => o.Nombre).IsRequired().HasMaxLength(150);
            entity.HasIndex(o => o.Codigo).IsUnique();

            // Los valores por defecto de la columna (16/8/31/3) los pone la migración para las
            // filas existentes; no van con HasDefaultValue porque EF tomaría un 0 tecleado como
            // "sin valor" y lo cambiaría por el defecto.
            entity.Property(o => o.RazonSocial).HasMaxLength(200);
            entity.Property(o => o.Rif).HasMaxLength(15);
            entity.Property(o => o.DireccionFiscal).HasMaxLength(300);
            entity.Property(o => o.Telefono).HasMaxLength(40);
            entity.Property(o => o.IvaGeneral).HasColumnType("decimal(5,2)");
            entity.Property(o => o.IvaReducida).HasColumnType("decimal(5,2)");
            entity.Property(o => o.IvaAdicional).HasColumnType("decimal(5,2)");
            entity.Property(o => o.IgtfPorcentaje).HasColumnType("decimal(5,2)");

            entity.Ignore(o => o.Etiqueta);
            entity.Ignore(o => o.EstadoTexto);
            entity.Ignore(o => o.DatosFiscalesCompletos);
        });

        modelBuilder.Entity<Usuario>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.NombreUsuario).IsRequired().HasMaxLength(60);
            entity.Property(u => u.NombreCompleto).IsRequired().HasMaxLength(150);
            entity.Property(u => u.PasswordHash).IsRequired().HasMaxLength(120);
            entity.Property(u => u.PasswordSalt).IsRequired().HasMaxLength(60);

            // Único en todo el sistema, no por organización: al autenticar todavía no se sabe
            // a qué organización pertenece quien escribe, así que un nombre repetido sería ambiguo.
            entity.HasIndex(u => u.NombreUsuario).IsUnique();

            entity.HasIndex(u => u.CajaId);
            entity.HasOne<Caja>().WithMany().HasForeignKey(u => u.CajaId).OnDelete(DeleteBehavior.Restrict);

            entity.Ignore(u => u.RolTexto);
            entity.Ignore(u => u.EstadoTexto);
            entity.Ignore(u => u.CajaTexto);
        });

        modelBuilder.Entity<PermisoUsuario>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Permiso).IsRequired().HasMaxLength(80);
            entity.Property(p => p.UsuarioNombre).HasMaxLength(60);
            entity.HasIndex(p => new { p.UsuarioId, p.Permiso }).IsUnique();

            entity.Ignore(p => p.EfectoTexto);
        });

        modelBuilder.Entity<PeticionCambio>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Permiso).IsRequired().HasMaxLength(80);
            entity.Property(p => p.Accion).IsRequired().HasMaxLength(120);
            entity.Property(p => p.TipoEntidad).HasMaxLength(60);
            entity.Property(p => p.EntidadId).HasMaxLength(60);
            entity.Property(p => p.EntidadDescripcion).HasMaxLength(300);
            entity.Property(p => p.Motivo).IsRequired().HasMaxLength(500);
            entity.Property(p => p.SolicitadoPorNombre).HasMaxLength(150);
            entity.Property(p => p.ResueltoPorNombre).HasMaxLength(150);
            entity.Property(p => p.ComentarioResolucion).HasMaxLength(500);

            entity.Ignore(p => p.EstaPendiente);
            entity.Ignore(p => p.EstadoTexto);
            entity.Ignore(p => p.Resumen);
        });

        // ---- Ventas: tasa de cambio y registro de ventas ----

        modelBuilder.Entity<TasaCambio>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Valor).HasColumnType("decimal(18,4)").IsRequired();

            // Una fila por día: respalda el "buscar o crear" de TasaCambioService.
            entity.HasIndex(t => new { t.OrganizacionId, t.Fecha }).IsUnique();

            entity.Ignore(t => t.FechaTexto);
            entity.Ignore(t => t.ValorTexto);
        });

        modelBuilder.Entity<ReembolsoVenta>(entity =>
        {
            entity.ToTable("ReembolsosVenta");
            entity.HasIndex(r => new { r.OrganizacionId, r.NotaCreditoId });
            entity.HasIndex(r => new { r.OrganizacionId, r.TurnoId });
            entity.Property(r => r.Monto).HasPrecision(18, 2);
            entity.Property(r => r.MontoBs).HasPrecision(18, 2);
            entity.Property(r => r.TasaBcv).HasPrecision(18, 4);
            entity.Property(r => r.Referencia).HasMaxLength(60);
            entity.Property(r => r.Motivo).HasMaxLength(500);
            entity.Property(r => r.MotivoAnulacion).HasMaxLength(500);
        });

        modelBuilder.Entity<OriginalFiscal>(entity =>
        {
            entity.ToTable("OriginalesFiscales", tabla => tabla.HasTrigger("TR_OriginalesFiscales_Inalterables"));
            entity.HasKey(o => o.VentaId);
            entity.Property(o => o.VentaId).ValueGeneratedNever();
            entity.Property(o => o.Extension).HasMaxLength(4);
            entity.HasOne<Venta>().WithOne().HasForeignKey<OriginalFiscal>(o => o.VentaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrdenCashea>(entity =>
        {
            entity.ToTable("OrdenesCashea");
            entity.HasIndex(o => new { o.OrganizacionId, o.Numero }).IsUnique();
            entity.HasIndex(o => new { o.OrganizacionId, o.FacturaId }).IsUnique()
                .HasFilter("[FacturaId] IS NOT NULL");
            entity.Property(o => o.Numero).HasMaxLength(60);
            entity.Property(o => o.Cliente).HasMaxLength(200);
            entity.Property(o => o.Caja).HasMaxLength(20);
            entity.Property(o => o.NumeroFiscal).HasMaxLength(30);
            entity.Property(o => o.InicialBs).HasPrecision(18, 2);
            entity.Property(o => o.FinanciadoBs).HasPrecision(18, 2);
            entity.HasOne<Venta>().WithMany().HasForeignKey(o => o.FacturaId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MovimientoCashea>(entity =>
        {
            entity.ToTable("MovimientosCashea");
            entity.HasIndex(m => new { m.OrganizacionId, m.FacturaId, m.Referencia }).IsUnique();
            entity.Property(m => m.Referencia).HasMaxLength(60);
            entity.Property(m => m.MontoBs).HasPrecision(18, 2);
            entity.Property(m => m.ComisionBs).HasPrecision(18, 2);
            entity.Property(m => m.ReducePendienteBs).HasPrecision(18, 2);
        });

        modelBuilder.Entity<ReglaDescuentoPago>(entity =>
        {
            entity.ToTable("ReglasDescuentoPago");
            entity.Property(r => r.Porcentaje).HasPrecision(5, 2);
            entity.HasIndex(r => new { r.OrganizacionId, r.Metodo }).IsUnique();
        });

        modelBuilder.Entity<Venta>(entity =>
        {
            entity.Property(v => v.DescuentoGeneralPorcentaje).HasPrecision(5, 2);
            entity.Property(v => v.DescuentoAutomaticoPorcentaje).HasPrecision(5, 2);
            entity.Property(v => v.DescuentoAprobadoPor).HasMaxLength(160);
            entity.Property(v => v.MotivoCortesia).HasMaxLength(300);
            entity.Ignore(v => v.EsCortesiaCompleta);
            entity.HasKey(v => v.Id);
            entity.Property(v => v.Numero).IsRequired().HasMaxLength(20);
            entity.Property(v => v.CajaCodigo).HasMaxLength(20);
            entity.Property(v => v.DocumentoAfectadoNumero).HasMaxLength(30);
            entity.Property(v => v.MotivoContingencia).HasMaxLength(300);
            entity.Ignore(v => v.PagosDelDocumento);
            entity.Property(v => v.Concepto).HasMaxLength(300);
            entity.Property(v => v.ClienteRif).HasMaxLength(34);
            entity.Property(v => v.ClienteNombre).HasMaxLength(200);
            entity.Property(v => v.ClienteDireccion).HasMaxLength(300);
            // Contacto del cliente al emitir (snapshot, como la dirección). Mismas longitudes que Clientes.
            entity.Property(v => v.ClienteTelefono).HasMaxLength(40);
            entity.Property(v => v.ClienteCorreo).HasMaxLength(120);
            entity.Property(v => v.MotivoAnulacion).HasMaxLength(500);
            entity.Property(v => v.NumeroFiscal).HasMaxLength(30);
            entity.Property(v => v.NumeroControl).HasMaxLength(30);
            entity.Property(v => v.SerialEmisor).HasMaxLength(40);
            entity.Property(v => v.DocumentoRuta).HasMaxLength(500);
            entity.Property(v => v.ConstanciaContingencia).HasMaxLength(120);
            entity.Ignore(v => v.FichaFiscal);
            entity.Ignore(v => v.ReferenciaFiscal);
            entity.Property(v => v.TasaCambioUsada).HasColumnType("decimal(18,4)").IsRequired();
            entity.Property(v => v.FechaVencimientoCredito);

            foreach (var monto in new[]
                     {
                         nameof(Venta.MontoExento), nameof(Venta.BaseGeneral), nameof(Venta.IvaGeneral),
                         nameof(Venta.BaseReducida), nameof(Venta.IvaReducida), nameof(Venta.BaseAdicional),
                         nameof(Venta.IvaAdicional), nameof(Venta.BaseIgtf), nameof(Venta.Igtf),
                         nameof(Venta.Total), nameof(Venta.Vuelto)
                     })
                entity.Property(monto).HasColumnType("decimal(18,2)");

            foreach (var porcentaje in new[]
                     {
                         nameof(Venta.PorcentajeGeneral), nameof(Venta.PorcentajeReducida),
                         nameof(Venta.PorcentajeAdicional), nameof(Venta.PorcentajeIgtf)
                     })
                entity.Property(porcentaje).HasColumnType("decimal(5,2)");

            // El correlativo se calcula como "el último + 1" antes de escribir; este índice es
            // la red por si dos puestos coincidieran — mismo criterio que Entradas/Salidas.
            entity.HasIndex(v => new { v.OrganizacionId, v.Numero }).IsUnique();
            entity.HasIndex(v => v.DocumentoAfectadoId);
            entity.HasIndex(v => new { v.OrganizacionId, v.Fecha });
            entity.HasIndex(v => v.CajaId);
            entity.HasIndex(v => v.TurnoId);
            entity.HasOne<Caja>().WithMany().HasForeignKey(v => v.CajaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Turno>().WithMany().HasForeignKey(v => v.TurnoId).OnDelete(DeleteBehavior.Restrict);

            entity.OwnsMany(v => v.Lineas, linea =>
            {
                linea.WithOwner().HasForeignKey("VentaId");
                linea.Property<int>("Id");
                linea.HasKey("Id");
                linea.ToTable("VentaLineas");
                linea.Property(x => x.Codigo).HasMaxLength(20);
                linea.Property(x => x.Descripcion).IsRequired().HasMaxLength(200);
                linea.Property(x => x.PresentacionNombre).HasMaxLength(40);
                linea.Property(x => x.Factor).HasColumnType("decimal(18,4)");
                // 3 decimales: a granel se vende por gramos (0,125 kg). Con 2 se guardaba 0,13 y
                // la factura no cuadraba con su monto ni con la salida del almacén.
                linea.Property(x => x.Cantidad).HasColumnType("decimal(18,3)");
                linea.Property(x => x.PrecioUnitarioUsd).HasColumnType("decimal(18,2)");
                linea.Property(x => x.PrecioUnitario).HasColumnType("decimal(18,2)");
                linea.Property(x => x.PorcentajeIva).HasColumnType("decimal(5,2)");
                linea.Property(x => x.Monto).HasColumnType("decimal(18,2)");
                linea.Property(x => x.DescuentoPorcentaje).HasPrecision(5, 2);
                linea.Property(x => x.DescuentoBs).HasPrecision(18, 2);
                linea.Property(x => x.NombreReceta).HasMaxLength(100);
                linea.Property(x => x.PorcentajeManoObra).HasPrecision(5, 2);
                linea.Property(x => x.Iva).HasColumnType("decimal(18,2)");

                linea.Ignore(x => x.CantidadBase);
                linea.Ignore(x => x.CantidadTexto);
                linea.Ignore(x => x.PrecioUnitarioTexto);
                linea.Ignore(x => x.MontoTexto);
                linea.Ignore(x => x.AlicuotaTexto);
            });

            entity.OwnsMany(v => v.Pagos, pago =>
            {
                pago.WithOwner().HasForeignKey("VentaId");
                pago.HasKey(p => p.Id);
                pago.ToTable("VentaPagos");
                pago.Property(x => x.MontoBs).HasColumnType("decimal(18,2)");
                pago.Property(x => x.MontoDivisa).HasColumnType("decimal(18,2)");
                pago.Property(x => x.Referencia).HasMaxLength(60);

                pago.Ignore(x => x.EsDivisa);
                pago.Ignore(x => x.MetodoTexto);
            });

            foreach (var derivada in new[]
                     {
                         nameof(Venta.Vigente), nameof(Venta.Signo), nameof(Venta.BaseImponible),
                         nameof(Venta.TotalIva), nameof(Venta.TotalConIva), nameof(Venta.TotalUsd),
                         nameof(Venta.EsConsumidorFinal), nameof(Venta.TipoTexto), nameof(Venta.TipoCorto),
                         nameof(Venta.EstadoTexto), nameof(Venta.FechaTexto), nameof(Venta.FechaHoraTexto),
                         nameof(Venta.ClienteTexto), nameof(Venta.ArticuloTexto), nameof(Venta.MetodoPagoTexto),
                         nameof(Venta.NumeroFiscalTexto), nameof(Venta.TotalTexto), nameof(Venta.TotalBsTexto),
                         nameof(Venta.TotalUsdTexto), nameof(Venta.EsOrdenEntrega),
                         nameof(Venta.EsVentaComercial), nameof(Venta.NumeroComercial)
                     })
                entity.Ignore(derivada);
        });

        // ---- Plantilla de ejemplo: Finanzas · Cuentas por Pagar y Banco ----
        //
        // Documentos planos, sin colecciones anidadas salvo FacturaProveedor.Lineas (OwnsMany):
        // no hace falta SqlAgregadoDataSource para CuentaBancaria/MovimientoBanco. Como en el
        // resto de las tablas planas, las relaciones son int sueltos (ProveedorId, CuentaId,
        // OrigenId) sin clave foránea real: la integridad es de la aplicación y cada documento
        // lleva su snapshot de texto (ProveedorNombre, CuentaNombre).

        modelBuilder.Entity<Proveedor>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Nombre).IsRequired().HasMaxLength(150);
            entity.Property(p => p.Rif).HasMaxLength(30);
            entity.Property(p => p.Telefono).HasMaxLength(30);
            entity.Property(p => p.Notas).HasMaxLength(500);

            entity.Ignore(p => p.EstadoTexto);
            entity.Ignore(p => p.Etiqueta);
        });

        modelBuilder.Entity<RetencionIvaRecibida>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.ToTable("RetencionesIvaRecibidas");
            entity.Property(r => r.VentaNumeroFiscal).HasMaxLength(30);
            entity.Property(r => r.ClienteRif).IsRequired().HasMaxLength(34);
            entity.Property(r => r.ClienteNombre).HasMaxLength(200);
            entity.Property(r => r.NumeroComprobante).IsRequired().HasMaxLength(20);
            entity.Property(r => r.Porcentaje).HasColumnType("decimal(5,2)");
            entity.Property(r => r.IvaFactura).HasColumnType("decimal(18,2)");
            entity.Property(r => r.MontoRetenido).HasColumnType("decimal(18,2)");

            // Una retención por factura, y un comprobante no se registra dos veces.
            entity.HasIndex(r => new { r.OrganizacionId, r.VentaId }).IsUnique();
            entity.HasIndex(r => new { r.OrganizacionId, r.ClienteRif, r.NumeroComprobante }).IsUnique();

            entity.Ignore(r => r.FechaTexto);
            entity.Ignore(r => r.MontoTexto);
        });

        // ---- Cajas y turnos ----

        modelBuilder.Entity<Caja>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Codigo).IsRequired().HasMaxLength(20);
            entity.Property(c => c.Nombre).HasMaxLength(100);
            entity.HasIndex(c => new { c.OrganizacionId, c.Codigo }).IsUnique();

            entity.Ignore(c => c.Etiqueta);
            entity.Ignore(c => c.EstadoTexto);
        });

        modelBuilder.Entity<Turno>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.CajaCodigo).HasMaxLength(20);
            entity.Property(t => t.UsuarioNombre).HasMaxLength(150);
            entity.Property(t => t.CerradoPorNombre).HasMaxLength(150);
            entity.Property(t => t.Observaciones).HasMaxLength(500);
            foreach (var monto in new[]
                     {
                         nameof(Turno.FondoBs), nameof(Turno.FondoDivisa), nameof(Turno.EsperadoBs),
                         nameof(Turno.EsperadoDivisa), nameof(Turno.ContadoBs), nameof(Turno.ContadoDivisa)
                     })
                entity.Property(monto).HasColumnType("decimal(18,2)");

            // A lo sumo un turno abierto por caja, aunque dos PCs lo abran a la vez: la
            // comprobación de TurnosService.Abrir no basta contra esa carrera, el índice sí.
            entity.HasIndex(t => t.CajaId)
                  .IsUnique()
                  .HasFilter($"[Estado] = {(int)EstadoTurno.Abierto}")
                  .HasDatabaseName("IX_Turnos_CajaId_Abierto");
            entity.HasIndex(t => new { t.OrganizacionId, t.Apertura });
            entity.HasOne<Caja>().WithMany().HasForeignKey(t => t.CajaId).OnDelete(DeleteBehavior.Restrict);

            foreach (var derivada in new[]
                     {
                         nameof(Turno.EstaAbierto), nameof(Turno.DiferenciaBs), nameof(Turno.DiferenciaDivisa),
                         nameof(Turno.EstadoTexto), nameof(Turno.AperturaTexto), nameof(Turno.CierreTexto),
                         nameof(Turno.FondoTexto), nameof(Turno.DiferenciaTexto), nameof(Turno.Cuadra)
                     })
                entity.Ignore(derivada);
        });

        modelBuilder.Entity<JornadaCaja>(entity =>
        {
            entity.ToTable("JornadasCaja");
            entity.Property(j => j.Dia).HasColumnType("date");
            entity.Property(j => j.SerialEmisor).HasMaxLength(40);
            entity.Property(j => j.MotivoRevision).HasMaxLength(500);
            entity.HasIndex(j => new { j.OrganizacionId, j.CajaId, j.Dia }).IsUnique();
            entity.HasOne<Caja>().WithMany().HasForeignKey(j => j.CajaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CierreZ>().WithMany().HasForeignKey(j => j.CierreZId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CierreZ>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.ToTable("CierresZ");
            entity.Property(c => c.CajaCodigo).HasMaxLength(20);
            entity.Property(c => c.SerialEmisor).HasMaxLength(40);
            entity.Property(c => c.CreadoPorNombre).HasMaxLength(150);
            foreach (var monto in new[]
                     {
                         nameof(CierreZ.Exento), nameof(CierreZ.BaseGeneral), nameof(CierreZ.IvaGeneral),
                         nameof(CierreZ.BaseReducida), nameof(CierreZ.IvaReducida), nameof(CierreZ.BaseAdicional),
                         nameof(CierreZ.IvaAdicional), nameof(CierreZ.Igtf), nameof(CierreZ.Total),
                         nameof(CierreZ.TotalSistema)
                     })
                entity.Property(monto).HasColumnType("decimal(18,2)");

            entity.HasIndex(c => new { c.OrganizacionId, c.CajaCodigo, c.NumeroZ }).IsUnique();

            foreach (var derivada in new[]
                     {
                         nameof(CierreZ.Diferencia), nameof(CierreZ.Cuadra), nameof(CierreZ.FechaTexto),
                         nameof(CierreZ.TotalTexto), nameof(CierreZ.TotalSistemaTexto), nameof(CierreZ.CuadraTexto)
                     })
                entity.Ignore(derivada);
        });

        modelBuilder.Entity<Cliente>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Rif).IsRequired().HasMaxLength(34);
            entity.Property(c => c.Nombre).IsRequired().HasMaxLength(200);
            entity.Property(c => c.DireccionFiscal).HasMaxLength(300);
            entity.Property(c => c.Telefono).HasMaxLength(40);
            entity.Property(c => c.Correo).HasMaxLength(120);
            entity.Property(c => c.LimiteCreditoBs).HasPrecision(18, 2);

            // Respaldo del "no repetir RIF" de ClientesService.Validar.
            entity.HasIndex(c => new { c.OrganizacionId, c.Rif }).IsUnique();

            entity.Ignore(c => c.EstadoTexto);
            entity.Ignore(c => c.Etiqueta);
        });

        modelBuilder.Entity<AbonoProveedor>(entity =>
        {
            entity.ToTable("AbonosProveedor");
            entity.HasIndex(a => new { a.OrganizacionId, a.FacturaProveedorId });
            entity.Property(a => a.CuentaNombre).HasMaxLength(120);
            entity.Property(a => a.Referencia).HasMaxLength(60);
            entity.Property(a => a.MotivoAnulacion).HasMaxLength(500);
            entity.Property(a => a.MontoPago).HasPrecision(18, 2);
            entity.Property(a => a.MontoAplicado).HasPrecision(18, 2);
            entity.Property(a => a.MontoBs).HasPrecision(18, 2);
            entity.Property(a => a.TasaBcv).HasPrecision(18, 4);
        });

        modelBuilder.Entity<RecetaVenta>(entity =>
        {
            entity.Property(r => r.Nombre).HasMaxLength(100);
            entity.HasIndex(r => new { r.OrganizacionId, r.Nombre }).IsUnique();
            entity.OwnsMany(r => r.Materiales, materiales =>
            {
                materiales.ToTable("MaterialesRecetaVenta");
                materiales.Property(m => m.Cantidad).HasPrecision(18, 3);
            });
        });

        modelBuilder.Entity<FacturaProveedor>(entity =>
        {
            entity.Property(f => f.MontoAbonado).HasPrecision(18, 2);
            entity.Property(f => f.TasaBcvPago).HasPrecision(18, 4);
            entity.Property(f => f.MontoPagoBs).HasPrecision(18, 2);
            entity.Property(f => f.MonedaPago).HasMaxLength(3);
            entity.HasKey(f => f.Id);
            entity.Property(f => f.NumeroDocumento).HasMaxLength(50);
            entity.Property(f => f.ProveedorNombre).HasMaxLength(150);
            entity.Property(f => f.Descripcion).HasMaxLength(500);
            entity.Property(f => f.MotivoAnulacion).HasMaxLength(500);
            entity.Property(f => f.Monto).HasColumnType("decimal(18,2)").IsRequired();

            entity.Ignore(f => f.EstaVencida);
            entity.Ignore(f => f.DiasParaVencer);
            entity.Ignore(f => f.EstadoTexto);
            entity.Ignore(f => f.MontoTexto);
            entity.Ignore(f => f.VencimientoTexto);
            entity.Ignore(f => f.PlazoTexto);

            entity.OwnsMany(f => f.Lineas, linea =>
            {
                linea.WithOwner().HasForeignKey("FacturaProveedorId");
                linea.Property<int>("Id");
                linea.HasKey("Id");
                linea.Property(x => x.DestinoTexto).HasMaxLength(150);
                linea.Property(x => x.CantidadTexto).HasMaxLength(50);
                linea.Property(x => x.PrecioUnitario).HasColumnType("decimal(18,2)");
                linea.Property(x => x.Subtotal).HasColumnType("decimal(18,2)");

                linea.Ignore(x => x.PrecioUnitarioTexto);
                linea.Ignore(x => x.SubtotalTexto);
            });
        });

        modelBuilder.Entity<AplicacionSaldoCliente>(entity =>
        {
            entity.ToTable("AplicacionesSaldoCliente");
            entity.HasIndex(a => new { a.OrganizacionId, a.CuentaOrigenId });
            entity.HasIndex(a => new { a.OrganizacionId, a.CuentaDestinoId });
            entity.Property(a => a.MontoBs).HasPrecision(18, 2);
            entity.Property(a => a.MotivoReversion).HasMaxLength(500);
        });

        modelBuilder.Entity<CuentaPorCobrar>(entity =>
        {
            entity.Ignore(c => c.ProximoVencimiento);
            entity.HasKey(c => c.Id);
            entity.Property(c => c.NumeroFactura).IsRequired().HasMaxLength(30);
            entity.Property(c => c.ClienteRif).HasMaxLength(34);
            entity.Property(c => c.ClienteNombre).IsRequired().HasMaxLength(200);
            entity.Property(c => c.TasaCambioEmision).HasColumnType("decimal(18,4)");
            foreach (var monto in new[]
                     {
                         nameof(CuentaPorCobrar.TotalFacturaBs), nameof(CuentaPorCobrar.PagoInicialBs),
                         nameof(CuentaPorCobrar.SaldoBs)
                     })
                entity.Property(monto).HasColumnType("decimal(18,2)");

            entity.HasIndex(c => new { c.OrganizacionId, c.VentaId }).IsUnique();
            entity.HasIndex(c => new { c.OrganizacionId, c.FechaVencimiento });

            foreach (var derivada in new[]
                     {
                         nameof(CuentaPorCobrar.SaldoUsdReferencia), nameof(CuentaPorCobrar.EstaVencida),
                         nameof(CuentaPorCobrar.DiasParaVencer), nameof(CuentaPorCobrar.EstadoTexto),
                         nameof(CuentaPorCobrar.ClienteTexto), nameof(CuentaPorCobrar.EmisionTexto),
                         nameof(CuentaPorCobrar.VencimientoTexto), nameof(CuentaPorCobrar.TotalTexto),
                         nameof(CuentaPorCobrar.SaldoTexto), nameof(CuentaPorCobrar.SaldoUsdTexto),
                         nameof(CuentaPorCobrar.PlazoTexto)
                     })
                entity.Ignore(derivada);
        });

        modelBuilder.Entity<CobroCliente>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Numero).IsRequired().HasMaxLength(20);
            entity.Property(c => c.MontoBs).HasColumnType("decimal(18,2)");
            entity.Property(c => c.MontoDivisa).HasColumnType("decimal(18,2)");
            entity.Property(c => c.TasaCambio).HasColumnType("decimal(18,4)");
            entity.Property(c => c.Referencia).HasMaxLength(60);
            entity.Property(c => c.CuentaBancariaNombre).HasMaxLength(120);
            entity.Property(c => c.MotivoAnulacion).HasMaxLength(500);
            entity.HasIndex(c => new { c.OrganizacionId, c.Numero }).IsUnique();
            entity.HasIndex(c => c.CuentaPorCobrarId);
            entity.HasIndex(c => c.TurnoId);

            foreach (var derivada in new[]
                     {
                         nameof(CobroCliente.Vigente), nameof(CobroCliente.EsDivisa), nameof(CobroCliente.EsEfectivo),
                         nameof(CobroCliente.MetodoTexto), nameof(CobroCliente.FechaTexto),
                         nameof(CobroCliente.MontoTexto), nameof(CobroCliente.MontoDivisaTexto),
                         nameof(CobroCliente.EstadoTexto)
                     })
                entity.Ignore(derivada);
        });

        modelBuilder.Entity<MovimientoCuentaPorCobrar>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.DocumentoOrigen).HasMaxLength(60);
            entity.Property(m => m.Descripcion).HasMaxLength(300);
            entity.Property(m => m.MontoBs).HasColumnType("decimal(18,2)");
            entity.HasIndex(m => new { m.CuentaPorCobrarId, m.Fecha });
            entity.HasIndex(m => m.DocumentoVentaId);
            entity.Ignore(m => m.EfectoBs);
            entity.Ignore(m => m.TipoTexto);
            entity.Ignore(m => m.FechaTexto);
            entity.Ignore(m => m.MontoTexto);
        });

        modelBuilder.Entity<CargoCliente>(entity =>
        {
            entity.HasIndex(c => new { c.OrganizacionId, c.CuentaPorCobrarId });
            entity.HasIndex(c => new { c.OrganizacionId, c.NotaDebitoId }).IsUnique()
                .HasFilter("[NotaDebitoId] IS NOT NULL AND [FechaReversion] IS NULL");
            entity.HasOne<CuentaPorCobrar>().WithMany().HasForeignKey(c => c.CuentaPorCobrarId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(c => c.MontoBs).HasPrecision(18, 2);
            entity.Property(c => c.Concepto).HasMaxLength(180);
            entity.Property(c => c.Referencia).HasMaxLength(60);
            entity.Property(c => c.MotivoReversion).HasMaxLength(300);
        });

        modelBuilder.Entity<RetencionIslrRecibida>(entity =>
        {
            entity.HasIndex(r => new { r.OrganizacionId, r.AgenteRif, r.Numero }).IsUnique()
                .HasFilter("[FechaReversion] IS NULL");
            entity.Property(r => r.AgenteRif).HasMaxLength(15);
            entity.Property(r => r.Numero).HasMaxLength(60);
            entity.Property(r => r.MontoBs).HasPrecision(18, 2);
            entity.Property(r => r.MotivoReversion).HasMaxLength(300);
            entity.OwnsMany(r => r.Aplicaciones, aplicacion =>
            {
                aplicacion.ToTable("AplicacionesRetencionIslr");
                aplicacion.WithOwner().HasForeignKey("RetencionIslrId");
                aplicacion.HasKey("RetencionIslrId", nameof(AplicacionRetencionIslr.CuentaPorCobrarId));
                aplicacion.HasOne<CuentaPorCobrar>().WithMany().HasForeignKey(a => a.CuentaPorCobrarId).OnDelete(DeleteBehavior.Restrict);
                aplicacion.Property(a => a.MontoBs).HasPrecision(18, 2);
            });
        });

        modelBuilder.Entity<CuentaBancaria>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Nombre).IsRequired().HasMaxLength(120);
            entity.Property(c => c.Banco).HasMaxLength(120);
            entity.Property(c => c.NumeroCuenta).HasMaxLength(40);
            entity.Property(c => c.Moneda).IsRequired().HasMaxLength(10);
            entity.Property(c => c.Notas).HasMaxLength(500);
            entity.Property(c => c.SaldoInicial).HasColumnType("decimal(18,2)").IsRequired();

            entity.Ignore(c => c.TipoTexto);
            entity.Ignore(c => c.EstadoTexto);
            entity.Ignore(c => c.NombreConMoneda);
            entity.Ignore(c => c.SaldoActual);
            entity.Ignore(c => c.SaldoActualTexto);
            entity.Ignore(c => c.SaldoInicialTexto);
            entity.Ignore(c => c.AperturaTexto);
            entity.Ignore(c => c.DetalleTexto);
        });

        modelBuilder.Entity<MovimientoBanco>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.CuentaNombre).HasMaxLength(120);
            entity.Property(m => m.Concepto).IsRequired().HasMaxLength(300);
            entity.Property(m => m.Referencia).HasMaxLength(60);
            entity.Property(m => m.MotivoAnulacion).HasMaxLength(500);
            entity.Property(m => m.Monto).HasColumnType("decimal(18,2)").IsRequired();

            // El extracto siempre se pide por cuenta y fecha; sin esto cada apertura de la
            // pantalla haría un recorrido completo de la tabla, que es la que más crece.
            entity.HasIndex(m => new { m.CuentaId, m.Fecha });

            // La consulta del anti-doble-asiento: antes de escribir un pago se comprueba que
            // ese documento no tenga ya el suyo.
            entity.HasIndex(m => new { m.Origen, m.OrigenId });

            entity.Ignore(m => m.Efecto);
            entity.Ignore(m => m.EsDerivado);
            entity.Ignore(m => m.TipoTexto);
            entity.Ignore(m => m.MontoTexto);
            entity.Ignore(m => m.EntradaTexto);
            entity.Ignore(m => m.SalidaTexto);
            entity.Ignore(m => m.FechaTexto);
            entity.Ignore(m => m.SaldoCorrido);
            entity.Ignore(m => m.SaldoCorridoTexto);
            entity.Ignore(m => m.EstadoTexto);
            entity.Ignore(m => m.CategoriaTexto);
            entity.Ignore(m => m.OrigenTexto);
            entity.Ignore(m => m.DocumentoTexto);
            entity.Ignore(m => m.ConciliacionTexto);
        });

        modelBuilder.Entity<EntregaEfectivo>(entity =>
        {
            entity.HasIndex(x => new { x.OrganizacionId, x.TurnoId, x.Moneda }).IsUnique();
            entity.HasOne<Turno>().WithMany().HasForeignKey(x => x.TurnoId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.MontoEntregado).HasPrecision(18, 2);
            entity.Property(x => x.FondoRetenido).HasPrecision(18, 2);
        });

        modelBuilder.Entity<AsignacionTurnoPunto>(entity =>
        {
            entity.ToTable("AsignacionesTurnoPunto");
            entity.HasIndex(a => new { a.OrganizacionId, a.Origen, a.OrigenId }).IsUnique();
            entity.HasOne<Turno>().WithMany().HasForeignKey(a => a.TurnoId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IngresoTesoreria>(entity =>
        {
            entity.HasIndex(x => x.OrganizacionId);
            entity.Property(x => x.Comision).HasPrecision(18, 2);
            entity.OwnsMany(x => x.Aplicaciones, detalle =>
            {
                detalle.ToTable("AplicacionesIngresoTesoreria");
                detalle.WithOwner().HasForeignKey("IngresoTesoreriaId");
                detalle.HasKey("IngresoTesoreriaId", nameof(AplicacionIngresoTesoreria.Origen), nameof(AplicacionIngresoTesoreria.OrigenId));
                detalle.Property(x => x.Monto).HasPrecision(18, 2);
            });
        });

        modelBuilder.Entity<ConceptoGastoFijo>(entity =>
        {
            entity.Property(c => c.Nombre).HasMaxLength(200);
            entity.Property(c => c.Categoria).HasMaxLength(80);
            entity.Property(c => c.Beneficiario).HasMaxLength(120);
            entity.Property(c => c.Version).IsRowVersion();
            entity.HasIndex(c => c.OrganizacionId);
        });

        modelBuilder.Entity<GastoVario>(entity =>
        {
            entity.Property(g => g.TasaBcvPago).HasPrecision(18, 4);
            entity.HasIndex(g => new { g.OrganizacionId, g.ConceptoGastoFijoId });
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Numero).IsRequired().HasMaxLength(20);
            entity.Property(g => g.Categoria).IsRequired().HasMaxLength(60);
            entity.Property(g => g.Concepto).IsRequired().HasMaxLength(200);
            entity.Property(g => g.Beneficiario).HasMaxLength(120);
            entity.Property(g => g.Referencia).HasMaxLength(60);
            entity.Property(g => g.CuentaNombre).HasMaxLength(120);
            entity.Property(g => g.CreadoPorNombre).HasMaxLength(120);
            entity.Property(g => g.MotivoAnulacion).HasMaxLength(500);
            entity.Property(g => g.Monto).HasColumnType("decimal(18,2)");
            entity.Property(g => g.TasaCambio).HasColumnType("decimal(18,4)");
            entity.Property(g => g.MontoBs).HasColumnType("decimal(18,2)");

            // Mismo criterio que Entradas/Salidas: el servicio numera "el último + 1" y el
            // índice único es la red si dos puestos coinciden.
            entity.HasIndex(g => new { g.OrganizacionId, g.Numero }).IsUnique();
            entity.HasIndex(g => new { g.OrganizacionId, g.Fecha });

            entity.Ignore(g => g.Vigente);
            entity.Ignore(g => g.FechaTexto);
            entity.Ignore(g => g.MonedaTexto);
            entity.Ignore(g => g.MontoTexto);
            entity.Ignore(g => g.MontoBsTexto);
            entity.Ignore(g => g.PagoTexto);
            entity.Ignore(g => g.EstadoTexto);
        });

        // ---- Inventario ----

        modelBuilder.Entity<FotoArticulo>(entity =>
        {
            entity.ToTable("FotosArticulos");
            entity.HasKey(f => f.ArticuloId);
            entity.HasOne<Articulo>().WithOne().HasForeignKey<FotoArticulo>(f => f.ArticuloId);
        });

        modelBuilder.Entity<Articulo>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Codigo).IsRequired().HasMaxLength(20);
            entity.Property(a => a.Descripcion).IsRequired().HasMaxLength(200);
            entity.Property(a => a.Categoria).HasMaxLength(60);
            entity.Property(a => a.Ubicacion).HasMaxLength(60);
            entity.Property(a => a.Notas).HasMaxLength(500);
            entity.Property(a => a.Minimo).HasColumnType("decimal(18,2)").IsRequired();
            entity.Property(a => a.PrecioVenta).HasColumnType("decimal(18,2)").IsRequired();
            entity.Property(a => a.PorcentajeManoObra).HasPrecision(5, 2);

            // Los artículos que ya existían quedan en la general (defaultValue de la migración);
            // el exento se marca a mano.
            entity.Ignore(a => a.AlicuotaTexto);

            // Bien o servicio (ordinal). Lo que ya existía queda como Bien (0) por la migración.
            entity.Ignore(a => a.EsServicio);
            entity.Ignore(a => a.EsGranel);
            entity.Property(a => a.CodigoBalanza).HasMaxLength(13);

            // Respalda el código aleatorio: si dos altas simultáneas generan el mismo candidato,
            // la segunda choca contra el índice en vez de duplicar el artículo.
            entity.HasIndex(a => new { a.OrganizacionId, a.Codigo }).IsUnique();

            // Equivalente en bolívares: NO se persiste, lo calcula AlmacenViewModel con la tasa
            // vigente antes de pintar la grilla — mismo criterio que Existencia.
            entity.Ignore(a => a.PrecioVentaBs);
            entity.Ignore(a => a.UltimoCostoUnitarioUsd);
            entity.Ignore(a => a.FotoPendiente);
            entity.Ignore(a => a.CambiarFoto);
            entity.Ignore(a => a.TieneFoto);
            entity.Ignore(a => a.PrecioVentaTexto);
            entity.Ignore(a => a.PrecioVentaBsTexto);

            // Existencia NO se persiste: es la suma del kardex, la rellena InventarioService.
            entity.Ignore(a => a.Existencia);
            entity.Ignore(a => a.BajoMinimo);
            entity.Ignore(a => a.SinExistencia);
            entity.Ignore(a => a.EstadoTexto);
            entity.Ignore(a => a.UnidadTexto);
            entity.Ignore(a => a.UnidadCorta);
            entity.Ignore(a => a.ExistenciaTexto);
            entity.Ignore(a => a.DisponibleTexto);
            entity.Ignore(a => a.CategoriaTexto);
            entity.Ignore(a => a.MinimoTexto);
            entity.Ignore(a => a.Etiqueta);
        });

        modelBuilder.Entity<EntradaInventario>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Numero).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ProveedorNombre).HasMaxLength(150);
            entity.Property(e => e.NumeroDocumento).HasMaxLength(50);
            entity.Property(e => e.CompradoPor).HasMaxLength(150);
            entity.Property(e => e.Observaciones).HasMaxLength(500);
            entity.Property(e => e.FacturaProveedorNumero).HasMaxLength(50);
            entity.Property(e => e.MotivoAnulacion).HasMaxLength(500);
            entity.Property(e => e.CreadoPorNombre).HasMaxLength(150);
            entity.Property(e => e.Total).HasColumnType("decimal(18,2)").IsRequired();

            // El correlativo se calcula como "el último + 1" antes de escribir; este índice es
            // la red que convierte una carrera entre dos puestos en un error, no en un duplicado.
            entity.HasIndex(e => new { e.OrganizacionId, e.Numero }).IsUnique();

            // El camino inverso del enlace a Finanzas: qué entrada originó una cuenta por pagar.
            entity.HasIndex(e => e.FacturaProveedorId);
            entity.HasIndex(e => e.VentaId);

            entity.Ignore(e => e.GeneraCuentaPorPagar);
            entity.Ignore(e => e.CuentaEnKardex);
            entity.Ignore(e => e.TipoTexto);
            entity.Ignore(e => e.EstadoTexto);
            entity.Ignore(e => e.OrigenTexto);
            entity.Ignore(e => e.TotalTexto);
            entity.Ignore(e => e.FechaTexto);
            entity.Ignore(e => e.VencimientoTexto);
            entity.Ignore(e => e.CuentaPorPagarTexto);
            entity.Ignore(e => e.CantidadLineas);
            entity.Ignore(e => e.TotalUnidades);

            entity.OwnsMany(e => e.Lineas, linea =>
            {
                linea.WithOwner().HasForeignKey("EntradaInventarioId");
                linea.Property<int>("Id");
                linea.HasKey("Id");
                linea.Property(x => x.ArticuloCodigo).HasMaxLength(20);
                linea.Property(x => x.ArticuloNombre).HasMaxLength(150);
                linea.Property(x => x.UnidadTexto).HasMaxLength(30);
                linea.Property(x => x.PresentacionNombre).HasMaxLength(40);
                linea.Property(x => x.Factor).HasColumnType("decimal(18,4)");
                linea.Property(x => x.CantidadPresentacion).HasColumnType("decimal(18,2)");
                // 4 decimales en la cantidad base: 3 × 0,946 L = 2,838 L no debe redondearse.
                linea.Property(x => x.Cantidad).HasColumnType("decimal(18,4)");
                linea.Property(x => x.PrecioUnitario).HasColumnType("decimal(18,2)");
                linea.Property(x => x.Subtotal).HasColumnType("decimal(18,2)");

                linea.Ignore(x => x.CantidadTexto);
                linea.Ignore(x => x.PrecioUnitarioTexto);
                linea.Ignore(x => x.SubtotalTexto);
                linea.Ignore(x => x.ArticuloTexto);
            });
        });

        modelBuilder.Entity<SalidaInventario>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Numero).IsRequired().HasMaxLength(20);
            entity.Property(s => s.DestinoDetalle).HasMaxLength(150);
            entity.Property(s => s.RetiradoPor).IsRequired().HasMaxLength(150);
            entity.Property(s => s.AutorizadoPorNombre).HasMaxLength(150);
            entity.Property(s => s.Observaciones).HasMaxLength(500);
            entity.Property(s => s.MotivoAnulacion).HasMaxLength(500);

            entity.HasIndex(s => new { s.OrganizacionId, s.Numero }).IsUnique();

            // El camino inverso del enlace a Ventas: qué salida generó una venta.
            entity.HasIndex(s => s.VentaId);

            entity.Ignore(s => s.CuentaEnKardex);
            entity.Ignore(s => s.DestinoTexto);
            entity.Ignore(s => s.MotivoTexto);
            entity.Ignore(s => s.EstadoTexto);
            entity.Ignore(s => s.FechaTexto);
            entity.Ignore(s => s.CantidadLineas);
            entity.Ignore(s => s.TotalUnidades);

            entity.OwnsMany(s => s.Lineas, linea =>
            {
                linea.WithOwner().HasForeignKey("SalidaInventarioId");
                linea.Property<int>("Id");
                linea.HasKey("Id");
                linea.Property(x => x.ArticuloCodigo).HasMaxLength(20);
                linea.Property(x => x.ArticuloNombre).HasMaxLength(150);
                linea.Property(x => x.UnidadTexto).HasMaxLength(30);
                // 4 decimales: la salida de una venta por presentación (3 × 0,946 L) es fraccionaria.
                linea.Property(x => x.Cantidad).HasColumnType("decimal(18,4)");

                linea.Ignore(x => x.CantidadTexto);
                linea.Ignore(x => x.ArticuloTexto);
            });
        });

        modelBuilder.Entity<RangoContingencia>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.ToTable("RangosContingencia");
            entity.Property(r => r.Prefijo).HasMaxLength(10);
            entity.Property(r => r.Imprenta).IsRequired().HasMaxLength(200);
            entity.Property(r => r.ImprentaRif).HasMaxLength(15);
            entity.Property(r => r.Autorizacion).HasMaxLength(100);
            entity.HasIndex(r => new { r.OrganizacionId, r.Prefijo, r.Desde }).IsUnique();

            foreach (var derivada in new[]
                     {
                         nameof(RangoContingencia.Usados), nameof(RangoContingencia.Total), nameof(RangoContingencia.Quedan),
                         nameof(RangoContingencia.RangoTexto), nameof(RangoContingencia.UsoTexto), nameof(RangoContingencia.EstadoTexto)
                     })
                entity.Ignore(derivada);
        });

        modelBuilder.Entity<RegistroAuditoria>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.ToTable("RegistrosAuditoria");
            entity.Property(r => r.UsuarioNombre).HasMaxLength(150);
            entity.Property(r => r.CajaCodigo).HasMaxLength(20);
            entity.Property(r => r.Equipo).HasMaxLength(100);
            entity.Property(r => r.Entidad).IsRequired().HasMaxLength(60);
            entity.Property(r => r.EntidadId).HasMaxLength(40);
            entity.Property(r => r.Resumen).HasMaxLength(400);
            entity.Property(r => r.Detalle).HasColumnType("nvarchar(max)");
            entity.HasIndex(r => new { r.OrganizacionId, r.Fecha });
            entity.HasIndex(r => new { r.Entidad, r.EntidadId });

            entity.Ignore(r => r.FechaTexto);
            entity.Ignore(r => r.AccionTexto);
            entity.Ignore(r => r.EntidadTexto);
        });

        modelBuilder.Entity<RegistroRespaldo>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.ToTable("Respaldos");
            entity.Property(r => r.Archivo).HasMaxLength(500);
            entity.Property(r => r.Equipo).HasMaxLength(100);
            entity.Property(r => r.UsuarioNombre).HasMaxLength(150);
            entity.Property(r => r.Error).HasMaxLength(2000);
            entity.HasIndex(r => r.Fecha);

            foreach (var derivada in new[]
                     {
                         nameof(RegistroRespaldo.FechaTexto), nameof(RegistroRespaldo.TipoTexto), nameof(RegistroRespaldo.OrigenTexto),
                         nameof(RegistroRespaldo.EstadoTexto), nameof(RegistroRespaldo.TamanoTexto),
                         nameof(RegistroRespaldo.DetalleTexto)
                     })
                entity.Ignore(derivada);
        });

        AplicarVersiones(modelBuilder);
        AplicarFiltroDeOrganizacion(modelBuilder);
    }

    /// <summary>
    /// Concurrencia optimista: la <c>Version</c> de toda <see cref="IConVersion"/> es una columna
    /// <c>rowversion</c>. Recorre el modelo, igual que el filtro de organización, para que una
    /// entidad nueva quede protegida con solo implementar la interfaz.
    /// </summary>
    private static void AplicarVersiones(ModelBuilder modelBuilder)
    {
        foreach (var tipo in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(IConVersion).IsAssignableFrom(tipo.ClrType) && !tipo.IsOwned())
                modelBuilder.Entity(tipo.ClrType).Property(nameof(IConVersion.Version)).IsRowVersion();
        }
    }

    /// <summary>
    /// Aísla las organizaciones: ninguna consulta devuelve filas de otra, sin que las fuentes
    /// de datos ni los ViewModels tengan que acordarse de filtrar.
    ///
    /// Recorre el modelo en vez de listar las entidades una por una, así una entidad nueva que
    /// implemente <see cref="IDeOrganizacion"/> queda aislada por el solo hecho de existir.
    /// Es fail-closed: sin ámbito fijado no se ve nada, en vez de verse todo.
    ///
    /// Para saltarlo hay que pedirlo explícitamente con <c>IgnoreQueryFilters()</c>, y hoy eso
    /// solo pasa en el login.
    /// </summary>
    private void AplicarFiltroDeOrganizacion(ModelBuilder modelBuilder)
    {
        var plantilla = typeof(AsoAdminisDbContext).GetMethod(
            nameof(FiltrarPorOrganizacion),
            BindingFlags.NonPublic | BindingFlags.Instance)!;

        foreach (var tipo in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(IDeOrganizacion).IsAssignableFrom(tipo.ClrType))
                plantilla.MakeGenericMethod(tipo.ClrType).Invoke(this, [modelBuilder]);
        }
    }

    /// <summary>
    /// El filtro en sí. Se escribe como lambda normal — y no armando el árbol de expresión a
    /// mano — porque así el compilador genera la captura de <c>_organizacionId</c> con la forma
    /// exacta que EF sabe convertir en parámetro de consulta. El modelo se compila una sola vez
    /// y el mismo modelo sirve para todas las organizaciones.
    /// </summary>
    private void FiltrarPorOrganizacion<T>(ModelBuilder modelBuilder) where T : class, IDeOrganizacion
    {
        modelBuilder.Entity<T>().HasQueryFilter(e => e.OrganizacionId == _organizacionId);
    }

    /// <summary>
    /// Estampa la organización activa en toda fila nueva que le pertenezca. Va aquí, en un solo
    /// sitio, en vez de en cada <c>Sql…DataSource</c>: olvidarlo en uno solo crearía filas
    /// huérfanas que después ninguna consulta devolvería.
    /// </summary>
    public override int SaveChanges()
    {
        EstamparOrganizacion();
        ProtegerDocumentosFiscales();
        ProtegerBitacora();

        var pendientes = CapturarAuditoria();
        if (pendientes.Count == 0)
        {
            var sinBitacora = base.SaveChanges();
            AnunciarSiEscribio(sinBitacora);
            return sinBitacora;
        }

        // El cambio y su fila de bitácora, juntos: si no hay una transacción en curso (la de
        // UnidadDeTrabajo, o una de EF), se abre una para los dos guardados.
        var propia = Database.CurrentTransaction is null && System.Transactions.Transaction.Current is null
            ? Database.BeginTransaction()
            : null;
        try
        {
            var filas = base.SaveChanges();
            RegistrosAuditoria.AddRange(ConstruirAuditoria(pendientes));
            base.SaveChanges();
            propia?.Commit();

            AnunciarSiEscribio(filas);
            return filas;
        }
        finally
        {
            propia?.Dispose();
        }
    }

    /// <summary>
    /// La variante asíncrona tiene que estampar igual. Se sobrescribe aunque hoy la capa de datos
    /// sea toda síncrona: el día que se agregue el primer <c>SaveChangesAsync</c>, sus filas
    /// nacerían con <c>OrganizacionId = 0</c> y el filtro global las haría invisibles al instante.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
                                                     CancellationToken cancellationToken = default)
    {
        EstamparOrganizacion();
        ProtegerDocumentosFiscales();
        ProtegerBitacora();

        var pendientes = CapturarAuditoria();
        var propia = pendientes.Count > 0 && Database.CurrentTransaction is null && System.Transactions.Transaction.Current is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            var filas = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pendientes.Count > 0)
            {
                RegistrosAuditoria.AddRange(ConstruirAuditoria(pendientes));
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }

            if (propia is not null)
                await propia.CommitAsync(cancellationToken);

            AnunciarSiEscribio(filas);
            return filas;
        }
        finally
        {
            if (propia is not null)
                await propia.DisposeAsync();
        }
    }

    // ---------------------------------------------------------------- Bitácora

    /// <summary>Un cambio visto antes de guardar; el alta se completa después (todavía no tiene Id).</summary>
    private sealed record CambioPendiente(
        EntityEntry Entrada,
        AccionAuditoria Accion,
        IReadOnlyDictionary<string, object?>? Antes,
        bool ReemplazoRenglones);

    /// <summary>
    /// La bitácora no se toca: ni la aplicación ni nadie la modifica o la borra. La base tiene
    /// además un trigger que lo impide por fuera (ver la migración IntegridadYBitacora).
    /// </summary>
    private void ProtegerBitacora()
    {
        if (ChangeTracker.Entries<RegistroAuditoria>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("La bitácora de auditoría no se puede modificar ni borrar.");
    }

    /// <summary>
    /// Qué se va a escribir, con cómo estaba antes. Va ANTES de guardar porque después las
    /// entradas ya no dicen qué eran. En una modificación los valores anteriores se leen de la
    /// base: las fuentes guardan entidades desprendidas (<c>Update</c>), que no traen originales.
    /// Los renglones (tipos owned) no se anotan uno por uno: se marca que cambiaron en su documento.
    /// </summary>
    private List<CambioPendiente> CapturarAuditoria()
    {
        var entradas = ChangeTracker.Entries().ToList();
        var renglonesNuevos = entradas.Any(e => e.Metadata.IsOwned() && e.State == EntityState.Added);

        var pendientes = new List<CambioPendiente>();
        foreach (var e in entradas)
        {
            // El historial de respaldos ya es un registro en sí: anotarlo en la bitácora sería duplicarlo.
            if (e.Metadata.IsOwned() || e.Entity is RegistroAuditoria or RegistroRespaldo)
                continue;

            switch (e.State)
            {
                case EntityState.Added:
                    pendientes.Add(new CambioPendiente(e, AccionAuditoria.Alta, null, false));
                    break;

                case EntityState.Modified:
                    // Sin ámbito (el login) el filtro de organización puede ocultar la fila a
                    // GetDatabaseValues; ahí sirven los originales, porque esas escrituras
                    // cargan la entidad rastreada.
                    var enBase = e.GetDatabaseValues() ?? e.OriginalValues;
                    pendientes.Add(new CambioPendiente(e, AccionAuditoria.Modificacion, Valores(enBase), renglonesNuevos));
                    break;

                case EntityState.Deleted:
                    pendientes.Add(new CambioPendiente(e, AccionAuditoria.Baja, Valores(e.OriginalValues), false));
                    break;
            }
        }

        return pendientes;
    }

    private List<RegistroAuditoria> ConstruirAuditoria(List<CambioPendiente> pendientes)
    {
        var sesion = SesionActual.Instancia;
        var ahora = DateTime.Now;
        var registros = new List<RegistroAuditoria>();

        foreach (var p in pendientes)
        {
            var despues = p.Accion == AccionAuditoria.Baja ? null : Valores(p.Entrada.CurrentValues);
            var cambios = Auditoria.Diferencias(p.Antes, despues).ToList();
            if (p.ReemplazoRenglones)
                cambios.Add(new CambioDeCampo("Renglones", string.Empty, "reemplazados"));

            // Un Update sin cambios reales (guardar sin tocar nada) no ensucia la bitácora.
            if (p.Accion == AccionAuditoria.Modificacion && cambios.Count == 0)
                continue;

            var entidad = p.Entrada.Metadata.ClrType.Name;
            var id = Auditoria.Texto(p.Entrada.Metadata.FindPrimaryKey() is { } clave
                ? p.Entrada.Property(clave.Properties[0].Name).CurrentValue
                : null);

            var organizacion = p.Entrada.Entity switch
            {
                IDeOrganizacion d when d.OrganizacionId != 0 => d.OrganizacionId,
                Organizacion o => o.Id,
                _ => _organizacionId ?? 0
            };
            if (organizacion == 0)
                continue;   // sin organización la fila sería invisible para siempre

            registros.Add(new RegistroAuditoria
            {
                OrganizacionId = organizacion,
                Fecha = ahora,
                UsuarioId = sesion.UsuarioActual?.Id,
                UsuarioNombre = sesion.UsuarioActual?.NombreCompleto ?? "(sistema)",
                CajaCodigo = sesion.CajaActual?.Codigo ?? string.Empty,
                Equipo = Environment.MachineName,
                Entidad = entidad,
                EntidadId = id,
                Accion = p.Accion,
                Resumen = Auditoria.Resumen(p.Accion, entidad, id, cambios),
                Detalle = Auditoria.Serializar(cambios)
            });
        }

        return registros;
    }

    private static Dictionary<string, object?> Valores(PropertyValues valores) =>
        valores.Properties.ToDictionary(p => p.Name, p => valores[p]);

    /// <summary>
    /// Avisa de la escritura para que la pantalla abierta se recargue sola (ver
    /// <see cref="CambiosDeDatos"/>). Va aquí por el mismo motivo que el estampado de arriba: es
    /// el único punto por el que pasan TODAS las escrituras de la aplicación —fuera de
    /// <c>BD/</c> nadie construye un <c>AsoAdminisDbContext</c>—, así que ninguna acción puede
    /// olvidarse de avisar, ni siquiera las que hace un servicio de dominio por su cuenta.
    ///
    /// Solo cuando la escritura llegó a la base: se llama DESPUÉS del <c>base.SaveChanges</c>,
    /// de modo que una excepción se propaga sin haber disparado ninguna recarga, y se comprueba
    /// que haya filas afectadas para no mover nada cuando no cambió nada.
    /// </summary>
    private static void AnunciarSiEscribio(int filasAfectadas)
    {
        if (filasAfectadas > 0)
            CambiosDeDatos.Publicar();
    }

    /// <summary>
    /// Inalterabilidad de los documentos fiscales (exigencia del SENIAT): un documento de venta
    /// emitido no se borra ni se edita. Va aquí, y no solo en <c>VentasService</c>, porque es el
    /// único punto por el que pasan TODAS las escrituras: ni un servicio nuevo ni un CRUD
    /// genérico puede saltárselo.
    ///
    /// Solo hay dos cambios legítimos sobre un documento ya guardado, y son los únicos que pasan:
    /// - transmitir uno de contingencia: <c>Estado</c> PendienteTransmitir → Registrada y su
    ///   <c>FechaTransmision</c>;
    /// - estamparle el reporte Z que lo cerró: <c>NumeroZ</c> de nulo a un valor.
    ///
    /// Por eso las fuentes de datos los escriben cargando la fila rastreada y cambiando solo ese
    /// campo (ver <c>SqlVentaDataSource</c>): un <c>Update</c> de entidad desprendida marca todas
    /// las columnas como modificadas y aquí se rechaza.
    /// </summary>
    private void ProtegerDocumentosFiscales()
    {
        if (ChangeTracker.Entries<OriginalFiscal>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("El original fiscal archivado es inalterable.");

        foreach (var e in ChangeTracker.Entries<Venta>())
        {
            if (e.State == EntityState.Deleted)
                throw new InvalidOperationException(
                    $"El documento {e.Entity.NumeroFiscalTexto} no se puede eliminar: un documento fiscal es inalterable.");

            if (e.State != EntityState.Modified)
                continue;

            var cambiadas = e.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToHashSet();
            cambiadas.Remove(nameof(IDeOrganizacion.OrganizacionId));

            var permitidas = new[] { nameof(Venta.Estado), nameof(Venta.FechaTransmision), nameof(Venta.NumeroZ),
                nameof(Venta.FinContingencia), nameof(Venta.ConstanciaContingencia) };
            var tocaExpediente = cambiadas.Overlaps([nameof(Venta.FinContingencia), nameof(Venta.ConstanciaContingencia), nameof(Venta.FechaTransmision)]);
            var expedienteValido = !tocaExpediente || e.Entity.EnContingencia &&
                e.OriginalValues.GetValue<EstadoVenta>(nameof(Venta.Estado)) == EstadoVenta.PendienteTransmitir;
            var prohibidas = cambiadas.Except(permitidas).ToList();

            var transicionValida =
                !cambiadas.Contains(nameof(Venta.Estado))
                || (e.OriginalValues.GetValue<EstadoVenta>(nameof(Venta.Estado)) == EstadoVenta.PendienteTransmitir
                    && e.Entity.Estado == EstadoVenta.Registrada);

            var zValido =
                !cambiadas.Contains(nameof(Venta.NumeroZ))
                || e.OriginalValues.GetValue<int?>(nameof(Venta.NumeroZ)) is null;

            if (prohibidas.Count > 0 || !transicionValida || !zValido || !expedienteValido)
                throw new InvalidOperationException(
                    $"El documento {e.Entity.NumeroFiscalTexto} no se puede modificar: un documento fiscal es inalterable. " +
                    "Para corregirlo, emita una nota de crédito o de débito.");
        }

        var hijos = ChangeTracker.Entries<VentaLinea>()
            .Cast<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry>()
            .Concat(ChangeTracker.Entries<VentaPago>());

        foreach (var e in hijos)
        {
            if (e.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException(
                    "Los renglones y pagos de un documento fiscal no se pueden modificar ni eliminar.");
        }
    }

    private void EstamparOrganizacion()
    {
        foreach (var entrada in ChangeTracker.Entries<IDeOrganizacion>())
        {
            if (entrada.Entity.OrganizacionId != 0)
                continue;

            if (entrada.State == EntityState.Added)
            {
                entrada.Entity.OrganizacionId = Ambito.Exigir();
                continue;
            }

            // Una MODIFICACIÓN que llega sin organización es el caso que dejaba filas huérfanas.
            //
            // Ninguno de los editores conserva OrganizacionId: todos construyen su resultado con
            // un `new` que copia los campos del formulario y nada más. Esa copia llega con 0, y
            // como el estampado solo miraba las filas nuevas, el UPDATE escribía 0 encima de la
            // organización buena. La fila seguía en la tabla, pero el filtro global la dejaba
            // fuera de TODA consulta: editar un registro equivalía a borrarlo de la vista.
            //
            // Se recupera el valor que tenía la fila antes del cambio, y solo si no hay (la
            // entidad se adjuntó desprendida, sin pasar por la base) se cae a la organización
            // activa. Así un update jamás mueve una fila de organización, ni siquiera por
            // accidente.
            if (entrada.State == EntityState.Modified)
            {
                var original = entrada.OriginalValues.GetValue<int>(nameof(IDeOrganizacion.OrganizacionId));
                entrada.Entity.OrganizacionId = original != 0 ? original : Ambito.Exigir();
            }
        }
    }
}
