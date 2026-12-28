using System.IO;
using System.Diagnostics;
using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ASO_ADMINIS.Tests;

/// <summary>
/// Solo corre con <c>ASO_PRUEBAS_SQL=1</c>: necesita SQL Server LocalDB. Las demás pruebas usan
/// fuentes en memoria y no lo tocan.
/// </summary>
public sealed class FactSqlAttribute : FactAttribute
{
    public FactSqlAttribute()
    {
        if (Environment.GetEnvironmentVariable("ASO_PRUEBAS_SQL") != "1")
            Skip = "Prueba de integración con SQL Server: activar con ASO_PRUEBAS_SQL=1.";
    }
}

/// <summary>
/// Una base LocalDB propia y temporal: se crea con todas las migraciones al empezar y se borra al
/// terminar. La cadena entra por la variable ASO_ConnectionStrings__AsoAdminisDb, que AppConfig
/// lee por encima de los appsettings, así que nunca se toca la base de la máquina.
/// </summary>
public sealed class BaseTemporal : IDisposable
{
    public Organizacion Organizacion { get; }
    public Caja Caja { get; }
    public Turno Turno { get; } = new();

    public BaseTemporal()
    {
        if (Environment.GetEnvironmentVariable("ASO_PRUEBAS_SQL") != "1")
        {
            Organizacion = new Organizacion();
            Caja = new Caja();
            return;
        }

        var nombre = $"AsoPruebaIntegracion_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable("ASO_ConnectionStrings__AsoAdminisDb",
            $"Server=(localdb)\\MSSQLLocalDB;Database={nombre};Trusted_Connection=True;TrustServerCertificate=True;");

        Esquema.Actualizar();

        using (var db = new AsoAdminisDbContext())
        {
            Organizacion = new Organizacion
            {
                Codigo = "PRB", Nombre = "Prueba", RazonSocial = "Comercio de Prueba, C.A.",
                Rif = "J-00002961-0", DireccionFiscal = "Caracas"
            };
            Escenario.ConfigurarClave(Organizacion);
            db.Organizaciones.Add(Organizacion);
            db.SaveChanges();
        }

        Ambito.Fijar(Organizacion);
        Caja = new SqlCajaDataSource().Add(new Caja { Codigo = "CAJA-01", Activa = true });

        // Un turno real: Ventas.TurnoId tiene clave foránea a Turnos.
        Turno = new SqlTurnoDataSource().Add(new Turno
        {
            CajaId = Caja.Id, CajaCodigo = Caja.Codigo, UsuarioId = 1, UsuarioNombre = "Pruebas",
            Estado = EstadoTurno.Abierto, Apertura = DateTime.Now
        });
    }

    public void Dispose()
    {
        if (Environment.GetEnvironmentVariable("ASO_PRUEBAS_SQL") != "1")
            return;

        Ambito.Fijar(null);
        using var db = new AsoAdminisDbContext();
        db.Database.EnsureDeleted();
    }
}

[CollectionDefinition("SQL", DisableParallelization = true)]
public sealed class ColeccionSql : ICollectionFixture<BaseTemporal>;

[Collection("SQL")]
public sealed class IntegracionSqlTests(BaseTemporal bd) : IDisposable
{
    private readonly IDisposable _unidad = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());

    public void Dispose() => _unidad.Dispose();

    // ---------------------------------------------------------------- Transacciones

    [FactSql]
    public void Si_la_operacion_falla_no_queda_nada_de_lo_escrito()
    {
        var proveedores = new SqlProveedorDataSource();
        var cuentas = new SqlCuentaBancariaDataSource();
        var nombre = $"Rollback {Guid.NewGuid():N}";

        Assert.Throws<InvalidOperationException>(() =>
            UnidadDeTrabajo.Ejecutar(null, () =>
            {
                // Dos fuentes, dos contextos, una transacción: no debe escalar a MSDTC.
                proveedores.Add(new Proveedor { Nombre = nombre, Rif = "J-00000000-0" });
                cuentas.Add(new CuentaBancaria { Nombre = nombre, Moneda = "Bs", FechaApertura = DateTime.Today });
                throw new InvalidOperationException("falla a propósito");
            }));

        Assert.DoesNotContain(proveedores.GetAll(), p => p.Nombre == nombre);
        Assert.DoesNotContain(cuentas.GetAll(), c => c.Nombre == nombre);
    }

    [FactSql]
    public void Si_la_operacion_termina_queda_todo()
    {
        var proveedores = new SqlProveedorDataSource();
        var nombre = $"Commit {Guid.NewGuid():N}";

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            proveedores.Add(new Proveedor { Nombre = nombre + " A", Rif = "J-00000000-0" });
            proveedores.Add(new Proveedor { Nombre = nombre + " B", Rif = "J-00000000-0" });
        });

        Assert.Equal(2, proveedores.GetAll().Count(p => p.Nombre.StartsWith(nombre)));
    }

    [FactSql]
    public void El_candado_de_documentos_hace_esperar_a_la_segunda_caja()
    {
        using var dentro = new ManualResetEventSlim();
        var reloj = new Stopwatch();

        var primera = Task.Run(() =>
        {
            using var _ = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
            UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
            {
                dentro.Set();
                Thread.Sleep(1500);
            });
        });

        dentro.Wait(TimeSpan.FromSeconds(10));
        reloj.Start();
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () => reloj.Stop());
        primera.Wait();

        Assert.True(reloj.ElapsedMilliseconds >= 1000, $"No esperó al candado ({reloj.ElapsedMilliseconds} ms)");
    }

    [FactSql]
    public void Dos_cajas_no_venden_la_misma_ultima_unidad()
    {
        var articulos = new SqlArticuloDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var articulo = articulos.Add(new Articulo
        {
            Codigo = $"U{Guid.NewGuid():N}"[..12], Descripcion = "Última unidad", Unidad = UnidadMedida.Pieza,
            PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento, Activo = true
        });
        entradas.Add(new EntradaInventario
        {
            Numero = $"ENT-{Guid.NewGuid():N}"[..20], Tipo = TipoEntrada.Ajuste, Estado = EstadoEntrada.Registrada,
            Fecha = DateTime.Today, FechaCreacion = DateTime.Now,
            Lineas = [new EntradaInventarioLinea { ArticuloId = articulo.Id, Cantidad = 1m, CantidadPresentacion = 1m, Factor = 1m }]
        });

        var resultados = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            using var u = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
            try
            {
                ServicioDeVentas().EmitirFactura(FacturaDe(articulo.Id), usuarioId: 1);
                return "vendida";
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
        })).ToArray();
        Task.WaitAll(resultados);

        Assert.True(resultados.Count(r => r.Result == "vendida") == 1, string.Join(" || ", resultados.Select(r => r.Result)));
        Assert.Single(resultados, r => r.Result != "vendida");
    }

    [FactSql]
    public void La_factura_con_recetas_recargada_en_sql_acredita_el_renglon_elegido()
    {
        var articulos = new SqlArticuloDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var material = articulos.Add(new Articulo
        {
            Codigo = $"MAT-{Guid.NewGuid():N}"[..16], Descripcion = "Aceite de prueba", Unidad = UnidadMedida.Litro,
            PrecioVenta = 5m, Alicuota = TipoAlicuota.General, Activo = true
        });
        var trabajo = articulos.Add(new Articulo
        {
            Codigo = $"MO-{Guid.NewGuid():N}"[..16], Descripcion = "Preparación a la medida", Tipo = TipoArticulo.Servicio,
            PorcentajeManoObra = 30m, Alicuota = TipoAlicuota.Exento, Activo = true
        });
        entradas.Add(new EntradaInventario
        {
            Numero = $"ENT-{Guid.NewGuid():N}"[..20], Tipo = TipoEntrada.Ajuste, Estado = EstadoEntrada.Registrada,
            Fecha = DateTime.Today, FechaCreacion = DateTime.Now,
            Lineas = [new EntradaInventarioLinea { ArticuloId = material.Id, Cantidad = 1m, CantidadPresentacion = 1m, Factor = 1m }]
        });

        var ventas = ServicioDeVentas();
        var clientes = new ClientesService(new SqlClienteDataSource(), new SesionTotal());
        var editor = new VentaEditorViewModel(new Venta(), [material, trabajo], clientes, ventas, 40m)
        {
            ClienteRif = "V-11111111", ClienteNombre = "Cliente", ClienteDireccion = "Caracas"
        };
        editor.PonerReceta(new RecetaVenta
        {
            Nombre = "Primera preparación", ServicioId = trabajo.Id,
            Materiales = [new MaterialRecetaVenta { ArticuloId = material.Id, Cantidad = 0.125m }]
        });
        editor.PonerReceta(new RecetaVenta
        {
            Nombre = "Segunda preparación", ServicioId = trabajo.Id,
            Materiales = [new MaterialRecetaVenta { ArticuloId = material.Id, Cantidad = 0.25m }]
        });
        var borrador = editor.ObtenerResultado();
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = borrador.Total }];
        var emitida = ventas.EmitirFactura(borrador, 1);

        var fuente = new SqlVentaDataSource();
        var factura = Assert.IsType<Venta>(fuente.GetById(emitida.Id));
        var grupos = factura.Lineas.GroupBy(l => l.NombreReceta).OrderBy(g => g.Key).ToArray();
        Assert.Equal(new int?[] { 1, 2, 3, 4 }, factura.Lineas.Select(l => l.RenglonFactura).Order());
        Assert.Equal(new[] { "Primera preparación (1)", "Segunda preparación (2)" }, grupos.Select(g => g.Key));
        var primera = grupos[0];
        var segunda = grupos[1];
        var manoObra = Assert.Single(segunda, l => l.EsServicio);
        var renglonMaterial = Assert.Single(segunda, l => !l.EsServicio);
        Assert.NotNull(manoObra.GrupoRecetaId);
        Assert.Equal(renglonMaterial.GrupoRecetaId, manoObra.GrupoRecetaId);
        Assert.All(primera, l => Assert.NotEqual(l.GrupoRecetaId, manoObra.GrupoRecetaId));
        Assert.Equal(30m, manoObra.PorcentajeManoObra);
        Assert.Equal(15m, manoObra.Monto);

        var notaMaterial = ventas.EmitirNotaCredito(factura, [(renglonMaterial, 0.125m)], "Devolución parcial", 1);
        Assert.Equal(29m, notaMaterial.Total);
        var entrada = Assert.Single(entradas.GetAll(), e => e.VentaId == notaMaterial.Id);
        Assert.Equal(0.125m, Assert.Single(entrada.Lineas).Cantidad);
        var notaTrabajo = ventas.EmitirNotaCredito(factura, [(manoObra, 1m)], "Trabajo no realizado", 1);
        Assert.Equal(15m, notaTrabajo.Total);
        Assert.DoesNotContain(entradas.GetAll(), e => e.VentaId == notaTrabajo.Id);
        var acreditada = Assert.Single(fuente.GetById(notaTrabajo.Id)!.Lineas);
        Assert.Equal(manoObra.GrupoRecetaId, acreditada.GrupoRecetaId);
        Assert.Equal(manoObra.RenglonFactura, acreditada.RenglonFactura);
        var historial = ventas.DevolucionesPorRenglon(factura);
        Assert.All(primera, l => Assert.False(historial.ContainsKey(l.RenglonFactura!.Value)));
    }

    // ---------------------------------------------------------------- Concurrencia optimista

    [FactSql]
    public async Task Factura_y_orden_simultaneas_comparten_correlativo_en_sql()
    {
        var articulo = new SqlArticuloDataSource().Add(new Articulo
        {
            Codigo = $"O{Guid.NewGuid():N}"[..12], Descripcion = "Servicio de despacho", Tipo = TipoArticulo.Servicio,
            Unidad = UnidadMedida.Pieza, PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento, Activo = true
        });
        var otraCaja = new SqlCajaDataSource().Add(new Caja
        {
            Codigo = $"O{Guid.NewGuid():N}"[..12], Activa = true
        });
        var otroTurno = new SqlTurnoDataSource().Add(new Turno
        {
            CajaId = otraCaja.Id, CajaCodigo = otraCaja.Codigo, UsuarioId = 1, UsuarioNombre = "Pruebas",
            Estado = EstadoTurno.Abierto, Apertura = DateTime.Now
        });
        using var inicio = new Barrier(2);

        Task<Venta> Registrar(bool esOrden) => Task.Run(() =>
        {
            using var unidad = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
            var servicio = esOrden ? ServicioDeVentas(otraCaja, otroTurno) : ServicioDeVentas();
            var borrador = FacturaDe(articulo.Id);
            Assert.True(inicio.SignalAndWait(TimeSpan.FromSeconds(10)));
            return esOrden ? servicio.RegistrarOrdenEntrega(borrador, 1) : servicio.EmitirFactura(borrador, 1);
        });

        var documentos = await Task.WhenAll(Registrar(false), Registrar(true));
        Assert.StartsWith("VTA-", documentos[0].Numero);
        Assert.StartsWith("ODE-", documentos[1].Numero);
        Assert.Equal(1, Math.Abs(int.Parse(documentos[0].Numero[4..]) - int.Parse(documentos[1].Numero[4..])));
        var guardada = new SqlVentaDataSource().GetById(documentos[1].Id);
        Assert.NotNull(guardada);
        Assert.True(guardada.EsOrdenEntrega);
        Assert.Equal(otroTurno.Id, guardada.TurnoId);
        Assert.Empty(guardada.NumeroFiscal);
    }

    [FactSql]
    public void La_segunda_edicion_sobre_una_version_vieja_choca()
    {
        var fuente = new SqlProveedorDataSource();
        var creado = fuente.Add(new Proveedor { Nombre = $"Conflicto {Guid.NewGuid():N}", Rif = "J-00000000-0" });

        var ventanaA = fuente.GetById(creado.Id)!;
        var ventanaB = fuente.GetById(creado.Id)!;

        ventanaA.Telefono = "Editado en A";
        fuente.Update(ventanaA);

        ventanaB.Telefono = "Editado en B";
        Assert.Throws<ConflictoDeEdicionException>(() => fuente.Update(ventanaB));

        Assert.Equal("Editado en A", fuente.GetById(creado.Id)!.Telefono);
    }

    // ---------------------------------------------------------------- Bitácora

    [FactSql]
    public void Cada_cambio_deja_su_fila_en_la_bitacora_con_antes_y_despues()
    {
        var fuente = new SqlProveedorDataSource();
        var creado = fuente.Add(new Proveedor { Nombre = $"Auditado {Guid.NewGuid():N}", Rif = "J-00000000-0", Telefono = "Ana" });

        var editado = fuente.GetById(creado.Id)!;
        editado.Telefono = "Luis";
        fuente.Update(editado);

        using var db = new AsoAdminisDbContext();
        var filas = db.RegistrosAuditoria
            .Where(r => r.Entidad == nameof(Proveedor) && r.EntidadId == creado.Id.ToString())
            .OrderBy(r => r.Id)
            .ToList();

        Assert.Equal([AccionAuditoria.Alta, AccionAuditoria.Modificacion], filas.Select(f => f.Accion).ToArray());
        var cambio = Assert.Single(Auditoria.Leer(filas[1].Detalle));
        Assert.Equal(new CambioDeCampo("Telefono", "Ana", "Luis"), cambio);
    }

    // ---------------------------------------------------------------- Seguridad

    [FactSql]
    public void El_bloqueo_se_guarda_sin_sesion_y_queda_en_la_bitacora()
    {
        var (hash, salt) = Passwords.Crear("Buena2026");
        var nombre = $"bloq{Guid.NewGuid():N}"[..16];
        new SqlUsuarioDataSource().Add(new Usuario
        {
            NombreUsuario = nombre, NombreCompleto = "Bloqueable", PasswordHash = hash, PasswordSalt = salt,
            Activo = true, Rol = Rol.Supervisor
        });

        // Como en el login: sin organización fijada.
        Ambito.Fijar(null);
        try
        {
            var auth = new AuthService(new SqlUsuarioDataSource());
            for (var i = 0; i < PoliticaSeguridad.IntentosAntesDeBloquear; i++)
                Assert.Null(auth.ValidarCredenciales(nombre, "mala1234"));

            Assert.Throws<SesionRechazadaException>(() => auth.ValidarCredenciales(nombre, "Buena2026"));
        }
        finally
        {
            Ambito.Fijar(bd.Organizacion);
        }

        var usuario = new SqlUsuarioDataSource().GetAll().Single(u => u.NombreUsuario == nombre);
        Assert.NotNull(usuario.BloqueadoHasta);

        using var db = new AsoAdminisDbContext();
        Assert.Contains(db.RegistrosAuditoria.Where(r => r.Entidad == nameof(Usuario) && r.EntidadId == usuario.Id.ToString()).ToList(),
                        r => r.Detalle.Contains(nameof(Usuario.BloqueadoHasta)));
    }

    // ---------------------------------------------------------------- Respaldos

    [FactSql]
    public void Soltar_el_candado_de_respaldo_lo_libera_para_las_otras_cajas()
    {
        var fuente = new SqlRespaldoDataSource();
        using (var candado = fuente.TomarCandadoDeRespaldo())
            Assert.NotNull(candado);

        // Otra caja: otra conexión, sin pool compartido con esta. Con la conexión devuelta al pool
        // y el candado sin soltar, lo vería tomado.
        var cadena = Environment.GetEnvironmentVariable("ASO_ConnectionStrings__AsoAdminisDb") + "Pooling=false;";
        using var otra = new Microsoft.Data.SqlClient.SqlConnection(cadena);
        otra.Open();
        using var comando = new Microsoft.Data.SqlClient.SqlCommand(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'ASO:Respaldo', @LockMode = 'Exclusive', " +
            "@LockOwner = 'Session', @LockTimeout = 0; SELECT @r;", otra);
        Assert.True((int)comando.ExecuteScalar()! >= 0);
    }

    [FactSql]
    public void El_respaldo_nativo_se_puede_restaurar_en_otra_base()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "aso-pruebas", Guid.NewGuid().ToString("N"));
        var copia = $"AsoPruebaRestaurada_{Guid.NewGuid():N}";
        var marca = $"Antes del respaldo {Guid.NewGuid():N}";
        new SqlProveedorDataSource().Add(new Proveedor { Nombre = marca, Rif = "J-00000000-0" });

        var servicio = new RespaldoService(new SqlRespaldoDataSource(), new OpcionesRespaldo(carpeta, null));
        var resultado = servicio.Respaldar(OrigenRespaldo.Manual, "pruebas");
        Assert.True(resultado.TodoBien, resultado.Resumen);

        var bak = resultado.Registros.Single(r => r.Tipo == TipoRespaldo.Nativo);
        Assert.True(bak.Verificado);
        Assert.True(File.Exists(bak.Archivo));

        try
        {
            using var db = new AsoAdminisDbContext();
            var archivos = db.Database.SqlQueryRaw<ArchivoLogico>(
                "RESTORE FILELISTONLY FROM DISK = {0}", bak.Archivo).ToList();
            var mover = string.Join(", ", archivos.Select(a =>
                $"MOVE N'{a.LogicalName}' TO N'{Path.Combine(carpeta, copia + (a.Type == "L" ? ".ldf" : ".mdf"))}'"));
            db.Database.ExecuteSqlRaw($"RESTORE DATABASE [{copia}] FROM DISK = N'{bak.Archivo}' WITH {mover}");

            var contados = db.Database.SqlQueryRaw<int>(
                $"SELECT COUNT(*) AS Value FROM [{copia}].dbo.Proveedores WHERE Nombre = {{0}}", marca).ToList();
            Assert.Equal(1, contados.Single());
        }
        finally
        {
            using var db = new AsoAdminisDbContext();
            db.Database.ExecuteSqlRaw($"IF DB_ID(N'{copia}') IS NOT NULL BEGIN ALTER DATABASE [{copia}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{copia}]; END");
            Directory.Delete(carpeta, recursive: true);
        }
    }

    [FactSql]
    public void La_foto_se_lee_por_separado_y_se_puede_reemplazar_y_quitar()
    {
        var articulos = new SqlArticuloDataSource();
        var articulo = articulos.Add(new Articulo
        {
            Codigo = $"F-{Guid.NewGuid():N}"[..18],
            Descripcion = "Artículo con foto",
            CambiarFoto = true,
            FotoPendiente = [1, 2, 3]
        });

        var copia = articulos.GetById(articulo.Id)!;
        Assert.Null(copia.FotoPendiente);
        Assert.Contains(articulo.Id, articulos.IdsConFoto());
        Assert.Equal(new byte[] { 1, 2, 3 }, articulos.LeerFoto(articulo.Id));
        copia.CambiarFoto = true;
        copia.FotoPendiente = [4, 5];
        articulos.Update(copia);
        Assert.Equal(new byte[] { 4, 5 }, articulos.LeerFoto(articulo.Id));
        copia.FotoPendiente = null;
        articulos.Update(copia);
        Assert.Null(articulos.LeerFoto(articulo.Id));
        Assert.DoesNotContain(articulo.Id, articulos.IdsConFoto());
    }

    [FactSql]
    public void El_registro_paginado_en_sql_conserva_el_resumen_completo()
    {
        var dia = new DateTime(2018, 3, 17);
        var fuente = new SqlVentaDataSource();
        var orden = fuente.Add(new Venta
        {
            Numero = "PAG-ODE", CajaId = bd.Caja.Id, Fecha = dia, Tipo = TipoDocumentoVenta.OrdenEntrega, Total = 10m
        });
        using (var db = new AsoAdminisDbContext())
        {
            db.Ventas.AddRange(Enumerable.Range(1, 49).Select(i => new Venta
            {
                Numero = $"PAG-{i:D2}", CajaId = bd.Caja.Id, Fecha = dia, Total = 10m
            }));
            db.Ventas.Add(new Venta { Numero = "PAG-FUERA-DE-CAJA", Fecha = dia, Total = 900m });
            db.SaveChanges();
        }

        var factura = fuente.Add(new Venta
        {
            Numero = "PAG-FACTURA", CajaId = bd.Caja.Id, Fecha = dia, Total = 12m, DocumentoAfectadoId = orden.Id,
            Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 10m, RegistradoEnOrdenEntrega = true }]
        });

        var ambito = new AmbitoRegistroVentas(false, bd.Caja.Id);
        var filtro = new FiltroRegistroVentas(ambito, "Hoy", "PAG", dia);
        var pagina = fuente.ConsultarRegistro(filtro, 1);
        var paginaOrden = fuente.ConsultarRegistro(filtro, 1, documento: orden.Id);
        var resumen = fuente.ResumirRegistro(ambito, dia);

        Assert.Equal(51, pagina.Total);
        Assert.Equal(50, pagina.Documentos.Count);
        Assert.Equal(factura.Id, pagina.Documentos[0].Id);
        Assert.Single(pagina.Documentos[0].Pagos);
        Assert.Equal(2, paginaOrden.Numero);
        Assert.Equal(orden.Id, Assert.Single(paginaOrden.Documentos).Id);
        Assert.Equal(502m, resumen.TotalMes);
        Assert.Equal(50, resumen.FacturasMes);
        Assert.Equal(1, resumen.OrdenesMes);
    }

    [FactSql]
    public void La_exportacion_portable_trae_todas_las_tablas_con_sus_renglones()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "aso-pruebas", Guid.NewGuid().ToString("N"));
        try
        {
            var fuente = new SqlVentaDataSource();
            var factura = fuente.Add(new Venta { Numero = "VTA-RESPALDO-FISCAL", NumeroFiscal = "F-RESPALDO" });
            var original = "%PDF-1.4\n%%EOF"u8.ToArray();
            fuente.ArchivarOriginal(new OriginalFiscal
            {
                VentaId = factura.Id, Contenido = original, Extension = ".pdf", ArchivadoEl = DateTime.Now
            });
            var ruta = Path.Combine(carpeta, "exportacion.zip");
            new SqlRespaldoDataSource().ExportacionPortable(ruta, "pruebas");

            using var zip = System.IO.Compression.ZipFile.OpenRead(ruta);
            using var manifiesto = System.Text.Json.JsonDocument.Parse(zip.GetEntry("manifiesto.json")!.Open());
            var tablas = manifiesto.RootElement.GetProperty("Tablas");

            using var db = new AsoAdminisDbContext();
            Assert.Equal(db.Proveedores.IgnoreQueryFilters().Count(), tablas.GetProperty("Proveedores").GetInt32());
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/Ventas.json");
            using var originales = System.Text.Json.JsonDocument.Parse(zip.GetEntry("tablas/OriginalesFiscales.json")!.Open());
            var archivado = Assert.Single(originales.RootElement.EnumerateArray(),
                o => o.GetProperty("VentaId").GetInt32() == factura.Id);
            Assert.Equal(original, archivado.GetProperty("Contenido").GetBytesFromBase64());
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/RegistrosAuditoria.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/GastosVarios.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/FotosArticulos.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/ReembolsosVenta.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/MovimientosCashea.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/ReglasDescuentoPago.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/AbonosProveedor.json");
            Assert.Contains(zip.Entries, e => e.FullName == "tablas/AplicacionesSaldoCliente.json");
            Assert.Equal(db.ConceptosGastosFijos.IgnoreQueryFilters().Count(), tablas.GetProperty("ConceptosGastosFijos").GetInt32());

            // Los renglones (owned) van anidados en su documento.
            using var entradas = System.Text.Json.JsonDocument.Parse(zip.GetEntry("tablas/EntradasInventario.json")!.Open());
            if (entradas.RootElement.GetArrayLength() > 0)
                Assert.True(entradas.RootElement[0].TryGetProperty("Lineas", out _));
        }
        finally
        {
            if (Directory.Exists(carpeta))
                Directory.Delete(carpeta, recursive: true);
        }
    }

    private sealed class ArchivoLogico
    {
        public string LogicalName { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
    }

    [FactSql]
    public void La_bitacora_no_se_puede_modificar_ni_por_fuera()
    {
        new SqlProveedorDataSource().Add(new Proveedor { Nombre = $"Para bitácora {Guid.NewGuid():N}", Rif = "J-00000000-0" });

        using var db = new AsoAdminisDbContext();
        Assert.ThrowsAny<Exception>(() => db.Database.ExecuteSqlRaw("UPDATE RegistrosAuditoria SET Resumen = N'borrado'"));
        Assert.ThrowsAny<Exception>(() => db.Database.ExecuteSqlRaw("DELETE FROM RegistrosAuditoria"));
        Assert.DoesNotContain(db.RegistrosAuditoria.ToList(), r => r.Resumen == "borrado");
    }

    [FactSql]
    public void Una_venta_a_credito_guarda_su_cuenta_y_un_cobro_bancario()
    {
        var articulos = new SqlArticuloDataSource();
        var salidas = new SqlSalidaInventarioDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var sesion = new SesionTotal { CajaActual = bd.Caja };
        sesion.UsuarioActual!.OrganizacionId = bd.Organizacion.Id;
        var cuentasBancarias = new SqlCuentaBancariaDataSource();
        var movimientosBanco = new SqlMovimientoBancoDataSource();
        var banco = new BancoService(movimientosBanco, cuentasBancarias, sesion);
        var cuentas = new SqlCuentaPorCobrarDataSource();
        var cobros = new SqlCobroClienteDataSource();
        var movimientos = new SqlMovimientoCuentaPorCobrarDataSource();
        new SqlTasaCambioDataSource().Add(new TasaCambio { Fecha = DateTime.Today, Valor = 40m });
        var tesoreria = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearTesoreria(sesion);
        var servicioCobrar = new CuentasPorCobrarService(cuentas, cobros, movimientos, banco,
            cuentasBancarias, new SqlTurnoDataSource(), new SqlTasaCambioDataSource(),
            new SqlOrganizacionDataSource(), sesion, tesoreria: tesoreria);
        var ventas = new VentasService(new SqlVentaDataSource(), articulos, salidas, entradas,
            new InventarioService(articulos, entradas, salidas), sesion, new EmisorDePrueba(),
            organizacion: () => bd.Organizacion, turno: () => bd.Turno,
            clientes: new ClientesService(new SqlClienteDataSource(), sesion),
            cuentasPorCobrar: servicioCobrar);
        var servicio = articulos.Add(new Articulo
        {
            Codigo = $"S{Guid.NewGuid():N}"[..12], Descripcion = "Servicio a crédito", Tipo = TipoArticulo.Servicio,
            PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento, Activo = true
        });
        var borrador = FacturaDe(servicio.Id);
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaVencimientoCredito = DateTime.Today.AddDays(30);
        borrador.Pagos = [];

        var factura = ventas.EmitirFactura(Escenario.AutorizarCredito(ventas, borrador), usuarioId: 1);
        var cuenta = servicioCobrar.DeLaFactura(factura.Id)!;
        var bancaria = cuentasBancarias.Add(new CuentaBancaria
        {
            Nombre = $"Cobranza {Guid.NewGuid():N}"[..30], Moneda = "Bs", Activa = true,
            FechaApertura = DateTime.Today.AddDays(-1)
        });
        var editor = new ASO_ADMINIS.Desktop.ViewModels.CobroClienteEditorViewModel(cuenta, servicioCobrar)
        {
            Monto = "150", Referencia = "TR-COBRO-001"
        };
        editor.MetodoSeleccionado = editor.Metodos.Single(m => m.Valor == MetodoPago.Transferencia);
        bool? guardado = null;
        editor.SolicitarCierre += (_, aceptado) => guardado = aceptado;
        editor.GuardarCommand.Execute(null);
        Assert.True(guardado == true, editor.ErrorValidacion);
        var recibo = servicioCobrar.RegistrarCobro(cuenta, editor.ObtenerResultado(), usuarioId: 1);

        Assert.Equal(400m, cuenta.TotalFacturaBs);
        Assert.Equal(250m, cuentas.GetById(cuenta.Id)!.SaldoBs);
        Assert.Equal(10m, cuenta.SaldoUsdReferencia);
        Assert.Equal(recibo.Id, Assert.Single(cobros.GetByCuenta(cuenta.Id)).Id);
        Assert.Null(recibo.CuentaBancariaId);
        Assert.Empty(movimientosBanco.GetByCuenta(bancaria.Id));
        Assert.Equal([TipoMovimientoCuentaPorCobrar.Apertura, TipoMovimientoCuentaPorCobrar.Cobro],
            movimientos.GetByCuenta(cuenta.Id).Select(m => m.Tipo).ToArray());

        var fondo = Assert.Single(tesoreria.FondosPendientes(),
            f => f.Origen == OrigenFondos.ReciboCliente && f.OrigenId == recibo.Id);
        Assert.Equal(TipoIngresoTesoreria.AbonoDirecto, fondo.Tipo);
        Assert.Equal("TR-COBRO-001", fondo.Referencia);
        Assert.Null(fondo.CuentaId);
        var asiento = tesoreria.RegistrarIngreso(fondo.Tipo,
            new AsientoBanco(bancaria.Id, fondo.Fecha, fondo.Referencia), 0m,
            [new AplicacionIngresoTesoreria { Origen = fondo.Origen, OrigenId = fondo.OrigenId, Monto = fondo.Monto }]);
        Assert.Equal(150m, asiento.Monto);
        Assert.Equal(CategoriaMovimiento.CobroCliente, asiento.Categoria);
        Assert.DoesNotContain(tesoreria.FondosPendientes(), f => f.Origen == fondo.Origen && f.OrigenId == fondo.OrigenId);
        Assert.Throws<InvalidOperationException>(() => servicioCobrar.AnularCobro(recibo, "Prueba de anulación", 1));
        banco.Anular(asiento, "Prueba de anulación");
        servicioCobrar.AnularCobro(recibo, "Prueba de anulación", 1);
        Assert.Equal(400m, cuentas.GetById(cuenta.Id)!.SaldoBs);
        Assert.DoesNotContain(tesoreria.FondosPendientes(), f => f.Origen == fondo.Origen && f.OrigenId == fondo.OrigenId);

        using var db = new AsoAdminisDbContext();
        var indices = db.Database.SqlQueryRaw<IndiceUnico>(
            "SELECT i.name AS Nombre, i.is_unique AS EsUnico FROM sys.indexes i " +
            "WHERE i.object_id IN (OBJECT_ID(N'CuentasPorCobrar'), OBJECT_ID(N'CobrosCliente')) " +
            "AND i.name IN (N'IX_CuentasPorCobrar_OrganizacionId_VentaId', N'IX_CobrosCliente_OrganizacionId_Numero')").ToList();
        Assert.Equal(2, indices.Count);
        Assert.All(indices, i => Assert.True(i.EsUnico));
    }

    private sealed class IndiceUnico
    {
        public string Nombre { get; set; } = string.Empty;
        public bool EsUnico { get; set; }
    }

    [FactSql]
    public async Task Solo_una_caja_puede_saldar_la_misma_factura_y_se_respeta_la_conciliacion()
    {
        var facturas = new SqlFacturaProveedorDataSource();
        var abonos = new SqlAbonoProveedorDataSource();
        var cuentas = new SqlCuentaBancariaDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var sesion = new SesionTotal();
        var banco = new BancoService(movimientos, cuentas, sesion);
        var servicio = new CuentasPorPagarService(facturas, banco, sesion, new SqlTasaCambioDataSource(), abonos);
        var cuenta = cuentas.Add(new CuentaBancaria
        {
            Nombre = $"Abonos {Guid.NewGuid():N}", Moneda = "Bs", FechaApertura = DateTime.Today
        });
        var factura = facturas.Add(new FacturaProveedor
        {
            NumeroDocumento = Guid.NewGuid().ToString("N"), MonedaDeuda = MonedaGasto.Bs,
            FechaEmision = DateTime.Today, Monto = 250m
        });
        var tareas = Enumerable.Range(1, 2).Select(i => Task.Run(() =>
        {
            try
            {
                servicio.RegistrarAbono(factura.Id, new AsientoBanco(cuenta.Id, DateTime.Today, $"REF-{i}"),
                    0m, true, null, 1, factura.Saldo);
                return true;
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("ya no está pendiente")) { return false; }
        }));
        Assert.Single(await Task.WhenAll(tareas), exito => exito);
        var abono = Assert.Single(servicio.Abonos(factura.Id));
        var asiento = Assert.Single(movimientos.GetByOrigen(OrigenMovimiento.AbonoProveedor, abono.Id));
        var conciliado = banco.Conciliar(asiento, 1);
        Assert.Throws<InvalidOperationException>(() => servicio.AnularAbono(abono.Id, "Prueba", 1));
        Assert.Equal(EstadoFacturaProveedor.Pagada, facturas.GetById(factura.Id)!.Estado);
        banco.Desconciliar(conciliado);
        servicio.AnularAbono(abono.Id, "Prueba", 1);
        Assert.Equal(250m, facturas.GetById(factura.Id)!.Saldo);
    }

    [FactSql]
    public void Una_entrada_de_compra_queda_en_usd_y_su_abono_bloquea_la_anulacion()
    {
        var facturas = new SqlFacturaProveedorDataSource();
        var abonos = new SqlAbonoProveedorDataSource();
        var cuentas = new SqlCuentaBancariaDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var sesion = new SesionTotal();
        var banco = new BancoService(movimientos, cuentas, sesion);
        var tasas = new TasasEnMemoria();
        tasas.Add(new TasaCambio { Fecha = DateTime.Today, Valor = 40m });
        var pagar = new CuentasPorPagarService(facturas, banco, sesion, tasas, abonos);
        var entradas = new SqlEntradaInventarioDataSource();
        var proveedores = new SqlProveedorDataSource();
        var articulos = new SqlArticuloDataSource();
        var servicio = new EntradasInventarioService(entradas, proveedores, facturas,
            new InventarioService(articulos, entradas, new SqlSalidaInventarioDataSource()), pagar, sesion);
        var proveedor = proveedores.GetAll().FirstOrDefault() ?? proveedores.Add(new Proveedor { Nombre = "Proveedor de prueba" });
        var articulo = articulos.Add(new Articulo
        {
            Codigo = $"A-{Guid.NewGuid():N}"[..18], Descripcion = "Producto para abono"
        });
        var entrada = servicio.Registrar(new EntradaInventario
        {
            Tipo = TipoEntrada.CompraProveedor, ProveedorId = proveedor.Id, ProveedorNombre = proveedor.Nombre,
            Fecha = DateTime.Today, FechaVencimiento = DateTime.Today.AddDays(15), NumeroDocumento = Guid.NewGuid().ToString("N"),
            Lineas = [new EntradaInventarioLinea
            {
                ArticuloId = articulo.Id, ArticuloNombre = articulo.Descripcion, Cantidad = 1m, CantidadPresentacion = 1m,
                Factor = 1m, PrecioUnitario = 10m, Subtotal = 10m
            }]
        }, 1);
        var factura = facturas.GetById(entrada.FacturaProveedorId!.Value)!;
        Assert.Equal(MonedaGasto.Usd, factura.MonedaDeuda);
        var cuenta = cuentas.Add(new CuentaBancaria { Nombre = $"Pago {Guid.NewGuid():N}", Moneda = "USD" });
        pagar.RegistrarAbono(factura.Id, new AsientoBanco(cuenta.Id, DateTime.Today, "AB1"), 2m, false, null, 1);

        Assert.Throws<InvalidOperationException>(() => servicio.Anular(entrada, "Error"));
        Assert.Equal(EstadoEntrada.Registrada, entradas.GetById(entrada.Id)!.Estado);
        pagar.AnularAbono(Assert.Single(pagar.Abonos(factura.Id)).Id, "Error", 1);
        servicio.Anular(entrada, "Error");
        Assert.Equal(EstadoFacturaProveedor.Anulada, facturas.GetById(factura.Id)!.Estado);
    }

    [FactSql]
    public async Task Aplicaciones_simultaneas_no_reutilizan_el_mismo_saldo_a_favor()
    {
        var sesion = new SesionTotal();
        var servicio = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearServicioCuentasPorCobrar(sesion);
        var cuentas = new SqlCuentaPorCobrarDataSource();
        var origen = cuentas.Add(new CuentaPorCobrar
        {
            VentaId = -11001, ClienteId = 101, NumeroFactura = "ORIGEN-CONCURRENTE",
            SaldoBs = -60m, Estado = EstadoCuentaPorCobrar.SaldoAFavor
        });
        var destinos = Enumerable.Range(1, 2).Select(i => cuentas.Add(new CuentaPorCobrar
        {
            VentaId = -11001 - i, ClienteId = 101, NumeroFactura = $"DESTINO-{i}",
            SaldoBs = 100m, TotalFacturaBs = 100m, FechaVencimiento = DateTime.Today
        })).ToList();
        var tareas = destinos.Select(destino => Task.Run(() =>
        {
            try { servicio.AplicarSaldo(origen.Id, destino.Id, 40m, 1); return true; }
            catch (InvalidOperationException ex) when (ex.Message.Contains("supera el saldo")) { return false; }
        }));
        Assert.Single(await Task.WhenAll(tareas), exito => exito);
        var aplicacion = Assert.Single(servicio.Aplicaciones(origen.Id));
        Assert.Equal(-20m, cuentas.GetById(origen.Id)!.SaldoBs);
        servicio.RevertirSaldo(aplicacion.Id, "Prueba", 1);
        Assert.Equal(-60m, cuentas.GetById(origen.Id)!.SaldoBs);
        Assert.All(destinos, d => Assert.Equal(100m, cuentas.GetById(d.Id)!.SaldoBs));
    }

    [FactSql]
    public async Task Cashea_y_reembolso_guardan_sus_asientos_y_respetan_el_ambito()
    {
        var ventas = new SqlVentaDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var sesion = new SesionTotal { CajaActual = bd.Caja };
        var reembolsos = new SqlReembolsoVentaDataSource();
        var cashea = new SqlMovimientoCasheaDataSource();
        var operaciones = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearOperacionesVenta(sesion);
        var articulo = new SqlArticuloDataSource().Add(new Articulo
        {
            Codigo = $"C-{Guid.NewGuid():N}"[..18], Descripcion = "Servicio de prueba Cashea", Activo = true,
            Tipo = TipoArticulo.Servicio, PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento
        });
        var cuenta = new SqlCuentaBancariaDataSource().Add(new CuentaBancaria
        {
            Nombre = $"Cuenta Cashea {Guid.NewGuid():N}", FechaApertura = DateTime.Today, Moneda = "Bs"
        });
        var ordenes = new SqlOrdenCasheaDataSource();
        var emisor = new EmisorDePrueba();
        var servicio = ServicioDeVentas(ordenesCashea: ordenes, emisor: emisor);
        var borrador = FacturaDe(articulo.Id);
        borrador.Pagos[0].MontoBs = 75m;
        borrador.Pagos.Add(new VentaPago { Metodo = MetodoPago.Debito, MontoBs = 30m });
        var dialogo = new ConfirmacionCasheaDePrueba<ASO_ADMINIS.Desktop.ViewModels.ConfirmacionPagoCasheaViewModel>();
        var editor = new ASO_ADMINIS.Desktop.ViewModels.OrdenCasheaEditorViewModel(borrador, servicio, dialogo)
        {
            Numero = "FIN-01", Inicial = "400"
        };
        editor.GuardarCommand.Execute(null);
        Assert.Null(editor.Confirmada);
        Assert.Equal("La inicial debe ser menor que el total de la venta.", editor.ErrorValidacion);
        Assert.Equal(0, dialogo.Confirmaciones);
        editor.Inicial = "100";
        Assert.Equal(300m, decimal.Parse(editor.Financiado));
        editor.GuardarCommand.Execute(null);
        Assert.Equal(1, dialogo.Confirmaciones);
        Assert.Null(editor.Confirmada);
        Assert.Null(editor.ErrorValidacion);
        Assert.DoesNotContain(ordenes.GetAll(), o => o.Numero == editor.Numero);
        Assert.Equal("100", editor.Inicial);
        Assert.Equal(75m, editor.Pagos[0].MontoValor);
        dialogo.Aceptar = true;
        editor.GuardarCommand.Execute(null);
        Assert.Equal(2, dialogo.Confirmaciones);
        Assert.NotNull(editor.Confirmada);
        var orden = Assert.Single(ordenes.GetAll(), o => o.Numero == editor.Numero);
        Assert.Equal(EstadoOrdenCashea.InicialConfirmada, orden.Estado);
        Assert.Throws<InvalidOperationException>(() => servicio.ConfirmarOrdenCashea(editor.Confirmada!, 100m, 300m));

        emisor.Fallo = new ASO_ADMINIS.Desktop.Services.Fiscal.EmisorFiscalException("Emisión rechazada");
        Assert.ThrowsAny<InvalidOperationException>(() => servicio.EmitirOrdenCashea(orden.Numero, 1));
        Assert.Equal(EstadoOrdenCashea.InicialConfirmada, ordenes.GetById(orden.Id)!.Estado);
        emisor.Fallo = new ASO_ADMINIS.Desktop.Services.Fiscal.EmisionInciertaException("Respuesta incierta de prueba");
        Assert.Throws<EmitidoSinGuardarException>(() => servicio.EmitirOrdenCashea(orden.Numero, 1));
        Assert.Equal(EstadoOrdenCashea.EmisionPorRevisar, ordenes.GetById(orden.Id)!.Estado);
        Assert.Throws<InvalidOperationException>(() => servicio.EmitirOrdenCashea(orden.Numero, 1));
        servicio.RevisarEmisionCashea(orden.Id);
        emisor.Fallo = null;

        Venta? Emitir()
        {
            try { return ServicioDeVentas(ordenesCashea: ordenes, emisor: emisor).EmitirOrdenCashea(orden.Numero, 1); }
            catch (InvalidOperationException) { return null; }
        }
        var resultados = await Task.WhenAll(Task.Run(Emitir), Task.Run(Emitir));
        var factura = Assert.Single(resultados.OfType<Venta>());
        Assert.Equal(1, emisor.Emisiones);
        Assert.Equal(5m, factura.Vuelto);
        var debito = Assert.Single(factura.Pagos, p => p.Metodo == MetodoPago.Debito);
        var tesoreria = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearTesoreria(sesion);
        var fondo = Assert.Single(tesoreria.FondosPendientes(), f => f.Origen == OrigenFondos.PagoFactura && f.OrigenId == debito.Id);
        Assert.Equal(orden.ConfirmadaEl, fondo.Fecha);
        Assert.Equal(30m, fondo.Monto);
        Assert.Equal(EstadoOrdenCashea.FacturaPorVincular, ordenes.GetById(orden.Id)!.Estado);
        Assert.Equal(factura.Id, ordenes.GetById(orden.Id)!.FacturaId);
        var dialogoVinculo = new ConfirmacionCasheaDePrueba<ASO_ADMINIS.Desktop.ViewModels.ConfirmacionVinculoCasheaViewModel>();
        var editorVinculo = new ASO_ADMINIS.Desktop.ViewModels.OrdenesCasheaViewModel(servicio, 1, factura.Id, dialogoVinculo);
        Assert.False(editorVinculo.PideConfirmacion);
        editorVinculo.GuardarCommand.Execute(null);
        Assert.Equal(1, dialogoVinculo.Confirmaciones);
        Assert.Null(editorVinculo.ErrorValidacion);
        Assert.Equal(EstadoOrdenCashea.FacturaPorVincular, ordenes.GetById(orden.Id)!.Estado);
        dialogoVinculo.Aceptar = true;
        editorVinculo.GuardarCommand.Execute(null);
        Assert.Equal(2, dialogoVinculo.Confirmaciones);
        Assert.Equal(EstadoOrdenCashea.Vinculada, ordenes.GetById(orden.Id)!.Estado);
        var nota = servicio.EmitirNotaCredito(factura, [(factura.Lineas[0], 1m)], "Devolución total", 1);

        Assert.Equal(0m, operaciones.DisponibleReembolso(nota.Id));
        operaciones.RegistrarCashea(factura.Id, null, DateTime.Today, "LIQ-01", 100m, 5m, cuenta.Id);
        operaciones.RegistrarCashea(factura.Id, nota.Id, DateTime.Today, "AJ-01", 275m, 0m, null);
        Assert.Throws<InvalidOperationException>(() =>
            operaciones.RegistrarCashea(factura.Id, nota.Id, DateTime.Today, "AJ-02", 25m, 0m, null));
        operaciones.RegistrarReembolso(nota.Id, DateTime.Today, MonedaGasto.Bs, 100m, cuenta.Id, "DEV-01", "Devolución");

        var liquidacion = operaciones.MovimientosCashea(factura.Id).Single(m => m.NotaCreditoId is null);
        Assert.Equal(95m, Assert.Single(movimientos.GetByOrigen(OrigenMovimiento.LiquidacionCashea, liquidacion.Id)).Monto);
        var reembolso = Assert.Single(operaciones.Reembolsos(nota.Id));
        var egreso = Assert.Single(movimientos.GetByOrigen(OrigenMovimiento.ReembolsoVenta, reembolso.Id));
        Assert.Equal(TipoMovimientoBanco.Salida, egreso.Tipo);
        Assert.Equal(0m, operaciones.DisponibleReembolso(nota.Id));

        var banco = new BancoService(movimientos, new SqlCuentaBancariaDataSource(), sesion);
        var conciliado = banco.Conciliar(egreso, 1);
        Assert.Throws<InvalidOperationException>(() => operaciones.AnularReembolso(reembolso.Id, "Error"));
        Assert.Null(reembolsos.GetById(reembolso.Id)!.FechaAnulacion);
        banco.Desconciliar(conciliado);
        operaciones.AnularReembolso(reembolso.Id, "Error");
        Assert.Equal(100m, operaciones.DisponibleReembolso(nota.Id));

        Ambito.Fijar(new Organizacion { Id = bd.Organizacion.Id + 1000 });
        try
        {
            Assert.Null(ventas.GetById(factura.Id));
            Assert.Null(reembolsos.GetById(reembolso.Id));
            Assert.Null(cashea.GetById(liquidacion.Id));
            Assert.Null(ordenes.GetById(orden.Id));
        }
        finally
        {
            Ambito.Fijar(bd.Organizacion);
        }
    }

    [FactSql]
    public void Una_factura_mixta_llega_a_banco_por_abono_liquidacion_y_deposito()
    {
        var turnos = new SqlTurnoDataSource();
        var cobros = new SqlCobroClienteDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var cuentas = new SqlCuentaBancariaDataSource();
        var caja = new SqlCajaDataSource().Add(new Caja { Codigo = "TES-01" });
        var sesion = new SesionTotal { CajaActual = caja };
        var tesoreria = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearTesoreria(sesion);
        var cxc = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearServicioCuentasPorCobrar(sesion);
        var servicioTurnos = new TurnosService(turnos, new SqlVentaDataSource(), sesion, cobros);
        var turno = servicioTurnos.Abrir(0m, 0m);
        var cuenta = cuentas.Add(new CuentaBancaria { Nombre = "Banco de tesorería", Moneda = "Bs" });
        var articulos = new SqlArticuloDataSource();
        var salidas = new SqlSalidaInventarioDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var articulo = articulos.Add(new Articulo
        {
            Codigo = $"TR-{Guid.NewGuid():N}"[..18], Descripcion = "Servicio de tesorería", Activo = true,
            Tipo = TipoArticulo.Servicio, PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento
        });
        var borrador = FacturaDe(articulo.Id);
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaVencimientoCredito = DateTime.Today.AddDays(15);
        borrador.Pagos =
        [
            new() { Metodo = MetodoPago.EfectivoBs, MontoBs = 100m },
            new() { Metodo = MetodoPago.PagoMovil, MontoBs = 50m, Referencia = "PM-001", CuentaBancariaId = cuenta.Id },
            new() { Metodo = MetodoPago.Debito, MontoBs = 200m, Referencia = "POS-001", CuentaBancariaId = cuenta.Id }
        ];
        var ventas = new VentasService(new SqlVentaDataSource(), articulos, salidas, entradas,
            new InventarioService(articulos, entradas, salidas), sesion, new EmisorDePrueba(),
            organizacion: () => bd.Organizacion, turno: servicioTurnos.TurnoParaFacturar,
            clientes: new ClientesService(new SqlClienteDataSource(), sesion), cuentasPorCobrar: cxc);
        var factura = ventas.EmitirFactura(Escenario.AutorizarCredito(ventas, borrador), 1);
        var guardada = new SqlVentaDataSource().GetById(factura.Id)!;
        Assert.All(guardada.Pagos, p =>
        {
            Assert.True(p.Id > 0);
            Assert.Null(p.CuentaBancariaId);
        });
        var debito = Assert.Single(guardada.Pagos, p => p.Metodo == MetodoPago.Debito);
        Assert.Empty(debito.Referencia);
        Assert.Empty(movimientos.GetByCuenta(cuenta.Id));

        var cuentaCliente = cxc.DeLaFactura(factura.Id)!;
        var recibo = cxc.RegistrarCobro(cuentaCliente, new CobroCliente
        {
            Metodo = MetodoPago.Credito, MontoBs = 50m, CuentaBancariaId = cuenta.Id,
            Referencia = "POS-002", Fecha = DateTime.Today
        }, 1);
        Assert.Empty(movimientos.GetByCuenta(cuenta.Id));

        servicioTurnos.Cerrar(turno, 100m, 0m, string.Empty);
        var entrega = tesoreria.RegistrarEntrega(turno.Id, MonedaGasto.Bs, 60m);
        var fondos = tesoreria.FondosPendientes();
        var deposito = Registrar(TipoIngresoTesoreria.Deposito, "DEP-001", 0m,
            fondos.Where(f => f.Origen == OrigenFondos.EntregaTurno && f.OrigenId == entrega.Id), 40m);
        var directo = Registrar(TipoIngresoTesoreria.AbonoDirecto, "PM-001", 0m,
            fondos.Where(f => f.Referencia == "PM-001"));
        var lote = Registrar(TipoIngresoTesoreria.LiquidacionPunto, "NETO-001", 10m,
            fondos.Where(f => (f.Origen == OrigenFondos.PagoFactura && f.OrigenId == debito.Id) ||
                              (f.Origen == OrigenFondos.ReciboCliente && f.OrigenId == recibo.Id)));

        Assert.Equal(40m, deposito.Monto);
        Assert.Contains(factura.NumeroFiscalTexto, tesoreria.Detalle(deposito));
        Assert.Equal(50m, directo.Monto);
        Assert.Equal(240m, lote.Monto);
        Assert.Equal(20m, Assert.Single(tesoreria.FondosPendientes(), f => f.OrigenId == entrega.Id && f.Origen == OrigenFondos.EntregaTurno).Monto);
        Assert.Throws<InvalidOperationException>(() => cxc.AnularCobro(recibo, "Prueba", 1));
        var banco = new BancoService(movimientos, cuentas, sesion);
        banco.Anular(lote, "Prueba de reapertura");
        cxc.AnularCobro(recibo, "Prueba", 1);
        Assert.False(cobros.GetById(recibo.Id)!.Vigente);
        var reabierto = Assert.Single(tesoreria.FondosPendientes(),
            f => f.Origen == OrigenFondos.PagoFactura && f.OrigenId == debito.Id);
        Assert.Equal(200m, reabierto.Monto);
        Assert.Empty(reabierto.Referencia);
        Assert.Null(reabierto.CuentaId);

        MovimientoBanco Registrar(TipoIngresoTesoreria tipo, string referencia, decimal comision,
            IEnumerable<FondoPendiente> fuentes, decimal? importe = null) => tesoreria.RegistrarIngreso(tipo,
            new AsientoBanco(cuenta.Id, DateTime.Today, referencia), comision,
            fuentes.Select(f => new AplicacionIngresoTesoreria { Origen = f.Origen, OrigenId = f.OrigenId, Monto = importe ?? f.Monto }).ToList());
    }

    [FactSql]
    public async Task BancoCreditoFaseDos_Transferencia_moneda_comision_y_reversion_atomica()
    {
        var cuentas = new SqlCuentaBancariaDataSource();
        var movimientos = new SqlMovimientoBancoDataSource();
        var sesion = new SesionTotal();
        var banco = new BancoService(movimientos, cuentas, sesion);
        var bs = cuentas.Add(new CuentaBancaria { Nombre = "Cambio bolívares", Moneda = "Bs", SaldoInicial = 2000m });
        var usd = cuentas.Add(new CuentaBancaria { Nombre = "Cambio dólares", Moneda = "USD", SaldoInicial = 100m });
        var hoy = DateTime.Today;

        var bancoConFallo = new BancoService(new BancoFallaEnSegundoAsiento(), cuentas, sesion);
        Assert.Throws<InvalidOperationException>(() => bancoConFallo.Transferir(bs.Id, usd.Id, 400m, hoy, "", "FALLA-FX", 1, 10m));
        Assert.Empty(movimientos.GetByCuenta(bs.Id));
        Assert.Empty(movimientos.GetByCuenta(usd.Id));

        using var inicio = new ManualResetEventSlim(false);
        var intentos = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            inicio.Wait();
            try { return banco.Transferir(bs.Id, usd.Id, 400m, hoy, "", "FX-01", 1, 10m, 1m, usd.Id).Salida; }
            catch (InvalidOperationException ex) when (ex.Message.Contains("esa referencia")) { return null; }
        })).ToArray();
        inicio.Set();
        var salida = Assert.Single((await Task.WhenAll(intentos)).OfType<MovimientoBanco>());
        var grupo = movimientos.GetByOrigen(OrigenMovimiento.Transferencia, salida.Id).ToList();
        Assert.Equal(3, grupo.Count);
        Assert.Equal(1600m, banco.SaldoDeLibro(bs.Id));
        Assert.Equal(109m, banco.SaldoDeLibro(usd.Id));
        var comision = Assert.Single(grupo, m => m.Categoria == CategoriaMovimiento.ComisionBancaria);
        var conciliada = banco.Conciliar(comision, 1);
        Assert.Throws<InvalidOperationException>(() => banco.Anular(salida, "Error de prueba"));
        banco.Desconciliar(conciliada);
        banco.Anular(comision, "Error de prueba");
        Assert.All(movimientos.GetByOrigen(OrigenMovimiento.Transferencia, salida.Id), m => Assert.Equal(EstadoMovimientoBanco.Anulado, m.Estado));
        Assert.Equal(2000m, banco.SaldoDeLibro(bs.Id));
        Assert.Equal(100m, banco.SaldoDeLibro(usd.Id));

        var inversa = banco.Transferir(usd.Id, bs.Id, 11m, hoy, "", "FX-02", 1, 450m);
        Assert.Equal(11m, inversa.Salida.Monto);
        Assert.Equal(450m, inversa.Entrada.Monto);
        Assert.Equal(2450m, banco.SaldoDeLibro(bs.Id));
        Assert.Equal(89m, banco.SaldoDeLibro(usd.Id));
    }

    [FactSql]
    public async Task BancoCreditoFaseDos_Limite_en_emision_con_anticipo_y_dos_cajas()
    {
        var articulos = new SqlArticuloDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var salidas = new SqlSalidaInventarioDataSource();
        var clientes = new SqlClienteDataSource();
        var cliente = clientes.Add(new Cliente { Rif = "V-78765432", Nombre = "Cliente con límite", DireccionFiscal = "Caracas", LimiteCreditoBs = 600m });
        var articulo = articulos.Add(new Articulo
        {
            Codigo = "CREDITO-LIMITE", Descripcion = "Revisión de equipo", Tipo = TipoArticulo.Servicio, PrecioVenta = 10m, Alicuota = TipoAlicuota.Exento
        });
        var otroTurno = new SqlTurnoDataSource().Add(new Turno
        {
            CajaId = new SqlCajaDataSource().Add(new Caja { Codigo = "LIMITE-02" }).Id,
            CajaCodigo = "LIMITE-02", UsuarioId = 1, Apertura = DateTime.Now
        });
        var emisor = new EmisorDePrueba();
        var uno = Servicio(bd.Caja, bd.Turno);
        var dos = Servicio(new SqlCajaDataSource().GetById(otroTurno.CajaId)!, otroTurno);
        var primera = uno.EmitirFactura(Escenario.AutorizarCredito(uno, BorradorCredito()), 1);
        using var inicio = new ManualResetEventSlim(false);
        var intentos = new[] { uno, dos }.Select(servicio => Task.Run(() =>
        {
            inicio.Wait();
            try { return servicio.EmitirFactura(Escenario.AutorizarCredito(servicio, BorradorCredito()), 1); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("límite de crédito")) { return null; }
        })).ToArray();
        inicio.Set();
        var segunda = Assert.Single((await Task.WhenAll(intentos)).OfType<Venta>());
        Assert.NotEqual(primera.Id, segunda.Id);
        var deuda = new SqlCuentaPorCobrarDataSource().GetByCliente(cliente.Id).ToList();
        Assert.Equal(2, deuda.Count);
        Assert.Equal(600m, deuda.Sum(c => c.SaldoBs));
        Assert.Equal(2, emisor.Emisiones);

        VentasService Servicio(Caja caja, Turno turno)
        {
            var sesion = new SesionTotal { CajaActual = caja };
            return new VentasService(new SqlVentaDataSource(), articulos, salidas, entradas,
                new InventarioService(articulos, entradas, salidas), sesion, emisor, turno: () => turno,
                clientes: new ClientesService(clientes, sesion),
                cuentasPorCobrar: ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearServicioCuentasPorCobrar(sesion));
        }

        Venta BorradorCredito()
        {
            var borrador = FacturaDe(articulo.Id);
            borrador.ClienteRif = cliente.Rif;
            borrador.ClienteNombre = cliente.Nombre;
            borrador.CondicionPago = CondicionVenta.Credito;
            borrador.FechaVencimientoCredito = DateTime.Today.AddDays(10);
            borrador.Pagos[0].MontoBs = 100m;
            return borrador;
        }
    }

    [FactSql]
    public void BancoCreditoFaseDos_Cargos_y_comprobante_Islr_reproyectan_saldo_y_se_revierten()
    {
        var sesion = new SesionTotal();
        var banco = new SqlMovimientoBancoDataSource();
        var cuentas = new SqlCuentaPorCobrarDataSource();
        var servicio = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearServicioCuentasPorCobrar(sesion);
        var una = Cuenta(-8301, 100m);
        var otra = Cuenta(-8302, 80m);
        var hoy = DateTime.Today;
        var cantidadAsientos = banco.GetAll().Count();

        var mora = servicio.RegistrarCargo(una.Id, TipoCargoCliente.Mora, hoy, hoy.AddDays(7), 15m, "Mora acordada", "AC-01", null);
        Assert.Equal(115m, cuentas.GetById(una.Id)!.SaldoBs);
        Assert.Equal(15m, Assert.Single(servicio.Cuotas(cuentas.GetById(una.Id)!), c => c.Vence == hoy.AddDays(7)).SaldoBs);
        servicio.RevertirCargo(mora.Id, "Corrección");
        Assert.Equal(100m, cuentas.GetById(una.Id)!.SaldoBs);
        Assert.Single(servicio.Cuotas(cuentas.GetById(una.Id)!));

        var nota = new Venta { Id = -8303, DocumentoAfectadoId = una.VentaId, Tipo = TipoDocumentoVenta.NotaDebito,
            NumeroFiscal = "ND-8303", Fecha = hoy, Total = 10m };
        servicio.AjustarPorNota(nota, 1);
        var vinculo = servicio.RegistrarCargo(una.Id, TipoCargoCliente.Interes, hoy, hoy.AddDays(10), 10m, "Interés", "ND-8303", nota.Id);
        Assert.Equal(110m, cuentas.GetById(una.Id)!.SaldoBs);
        Assert.Equal(10m, Assert.Single(servicio.Cuotas(cuentas.GetById(una.Id)!), c => c.Vence == hoy.AddDays(10)).SaldoBs);
        servicio.RevertirCargo(vinculo.Id, "Se corrige el vínculo");
        Assert.Equal(110m, cuentas.GetById(una.Id)!.SaldoBs);

        var reparto = new[] { new AplicacionRetencionIslr { CuentaPorCobrarId = una.Id, MontoBs = 20m },
            new AplicacionRetencionIslr { CuentaPorCobrarId = otra.Id, MontoBs = 30m } };
        Assert.Throws<InvalidOperationException>(() => servicio.RegistrarRetencionIslr(una.ClienteId, "J-00002961-0", "EXCESO", hoy, 81m,
            [new AplicacionRetencionIslr { CuentaPorCobrarId = otra.Id, MontoBs = 81m }]));
        var retencion = servicio.RegistrarRetencionIslr(una.ClienteId, "J-00002961-0", "ISLR-8301", hoy, 50m, reparto);
        Assert.Equal(90m, cuentas.GetById(una.Id)!.SaldoBs);
        Assert.Equal(50m, cuentas.GetById(otra.Id)!.SaldoBs);
        Assert.Throws<InvalidOperationException>(() => servicio.RegistrarRetencionIslr(una.ClienteId, "J-00002961-0", "islr-8301", hoy, 50m, reparto));
        Assert.Equal(retencion.Id, Assert.Single(servicio.RetencionesIslr(otra.Id)).Id);
        servicio.RevertirRetencionIslr(retencion.Id, "Comprobante sustituido");
        Assert.Equal(110m, cuentas.GetById(una.Id)!.SaldoBs);
        Assert.Equal(80m, cuentas.GetById(otra.Id)!.SaldoBs);
        Assert.NotNull(Assert.Single(servicio.RetencionesIslr(una.Id)).FechaReversion);
        Assert.Equal(cantidadAsientos, banco.GetAll().Count());

        CuentaPorCobrar Cuenta(int ventaId, decimal monto) => cuentas.Add(new CuentaPorCobrar
        {
            VentaId = ventaId, ClienteId = 8300, NumeroFactura = $"F-{Math.Abs(ventaId)}", TotalFacturaBs = monto, SaldoBs = monto,
            FechaEmision = DateTime.Today.AddDays(-30), FechaVencimiento = DateTime.Today.AddDays(-10)
        });
    }

    private sealed class BancoFallaEnSegundoAsiento : SqlMovimientoBancoDataSource
    {
        private int _cantidad;
        public override MovimientoBanco Add(MovimientoBanco item) => ++_cantidad == 2
            ? throw new InvalidOperationException("Falla simulada en el segundo asiento.") : base.Add(item);
    }

    // ---------------------------------------------------------------- Apoyo

    [FactSql]
    public async Task Jornada_bloquea_el_dia_siguiente_y_recupera_un_Z_sin_repetirlo()
    {
        var caja = new SqlCajaDataSource().Add(new Caja { Codigo = "JOR-Z" });
        var usuario = new SesionTotal { CajaActual = caja };
        var fuenteTurnos = new SqlTurnoDataSource();
        var fuenteJornadas = new SqlJornadaCajaDataSource();
        var fuenteVentas = new SqlVentaDataSource();
        var fuenteZ = new SqlCierreZDataSource();
        var ahora = DateTime.Today.AddDays(-1).AddHours(16);
        var calendario = new JornadasCaja(fuenteJornadas, fuenteTurnos, () => ahora);
        var turnos = new TurnosService(fuenteTurnos, fuenteVentas, usuario, jornadas: calendario);
        var emisor = new EmisorJornadaPrueba(() => ahora);
        var fiscal = new CierreService(fuenteVentas, fuenteZ, emisor, usuario);
        var cierre = new CierreJornadaService(calendario, turnos, fiscal, usuario);

        var primerTurno = turnos.Abrir(25m, 0m);
        turnos.Cerrar(primerTurno, 25m, 0m, string.Empty);
        Assert.Equal(0, emisor.EmisionesZ);
        var ultimoTurno = turnos.Abrir(30m, 0m);
        var dia = ahora.Date;
        var facturaDelTurno = fuenteVentas.Add(new Venta
        {
            Numero = "VTA-JORNADA-Z", NumeroFiscal = "JOR-000001", NumeroControl = "JOR-01",
            Fecha = ahora, CajaId = caja.Id, CajaCodigo = caja.Codigo, TurnoId = ultimoTurno.Id,
            SerialEmisor = "SIM-JOR", Total = 50m
        });
        ahora = ahora.AddDays(1);
        Assert.Throws<InvalidOperationException>(() => turnos.Abrir(0m, 0m));
        Assert.Contains("cierre pendiente", calendario.Impedimento(caja));
        var articulos = new SqlArticuloDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var salidas = new SqlSalidaInventarioDataSource();
        var ventas = new VentasService(fuenteVentas, articulos, salidas, entradas,
            new InventarioService(articulos, entradas, salidas), usuario, emisor,
            turno: turnos.TurnoParaFacturar, jornadas: calendario);
        Assert.False(ventas.PuedeFacturar(out var impedimentoVentas));
        Assert.Contains("cierre pendiente", impedimentoVentas);

        usuario.Negados.Add(Permisos.Ventas.CierreZ);
        Assert.Throws<InvalidOperationException>(() => cierre.Cerrar(dia, ultimoTurno, 0, 0, "Sin efectivo verificable", true));
        Assert.True(fuenteTurnos.GetById(ultimoTurno.Id)!.EstaAbierto);
        usuario.Negados.Remove(Permisos.Ventas.CierreZ);

        emisor.Fallo = new ASO_ADMINIS.Desktop.Services.Fiscal.EmisorFiscalException("Emisión rechazada");
        Assert.Throws<InvalidOperationException>(() => cierre.Cerrar(dia, ultimoTurno, 0, 0, "No fue posible verificar el efectivo", true));
        var arqueo = fuenteTurnos.GetById(ultimoTurno.Id)!;
        Assert.False(arqueo.EstaAbierto);
        Assert.True(arqueo.SinArqueo);
        Assert.False(arqueo.Cuadra);
        var bitacora = new SqlBitacoraDataSource().Consultar(ahora.Date, ahora.Date, ultimoTurno.Id.ToString(), nameof(Turno), 20);
        Assert.Contains(bitacora, r => Auditoria.Leer(r.Detalle).Any(c => c.Campo == nameof(Turno.SinArqueo) && c.Despues == "Sí"));
        var pendiente = Assert.IsType<JornadaCaja>(cierre.Actual);
        Assert.Equal(EstadoJornadaCaja.ZPendiente, pendiente.Estado);
        var tesoreria = ASO_ADMINIS.Desktop.Configuration.DataSourceFactory.CrearTesoreria(usuario);
        Assert.DoesNotContain(tesoreria.Entregas(), e => e.TurnoId == ultimoTurno.Id);

        emisor.Fallo = new ASO_ADMINIS.Desktop.Services.Fiscal.EmisionInciertaException("Respuesta perdida");
        Assert.Throws<InvalidOperationException>(() => cierre.CompletarZ(pendiente.Id));
        var recuperado = new CierreJornadaService(new JornadasCaja(fuenteJornadas, fuenteTurnos, () => ahora), turnos, fiscal, usuario);
        Assert.Equal(EstadoJornadaCaja.ZPorVerificar, recuperado.Actual!.Estado);
        Assert.Throws<InvalidOperationException>(() => recuperado.CompletarZ(pendiente.Id));
        Assert.Equal(1, emisor.EmisionesZ);

        bool Revisar()
        {
            try { recuperado.Revisar(pendiente.Id, "Reporte cotejado en la máquina", emisor.UltimoZ); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var resultados = await Task.WhenAll(Task.Run(Revisar), Task.Run(Revisar));
        Assert.Single(resultados, r => r);
        Assert.Equal(EstadoJornadaCaja.Cerrada, fuenteJornadas.GetById(pendiente.Id)!.Estado);
        var z = Assert.Single(fuenteZ.GetAll(), z => z.CajaCodigo == caja.Codigo);
        Assert.Equal(ahora, z.Fecha);
        Assert.True(z.Cuadra);
        Assert.Equal(z.NumeroZ, fuenteVentas.GetById(facturaDelTurno.Id)!.NumeroZ);
        Assert.Null(calendario.Impedimento(caja));
        Assert.True(turnos.Abrir(0m, 0m).EstaAbierto);
    }

    [FactSql]
    public void Jornada_digital_cierra_una_sola_vez_sin_Z()
    {
        var caja = new SqlCajaDataSource().Add(new Caja { Codigo = "JOR-DIG" });
        var sesion = new SesionTotal { CajaActual = caja };
        sesion.Negados.Add(Permisos.Ventas.CierreZ);
        var ahora = DateTime.Today.AddHours(17);
        var fuenteTurnos = new SqlTurnoDataSource();
        var ventas = new SqlVentaDataSource();
        var calendario = new JornadasCaja(new SqlJornadaCajaDataSource(), fuenteTurnos, () => ahora);
        var turnos = new TurnosService(fuenteTurnos, ventas, sesion, jornadas: calendario);
        var emisor = new EmisorJornadaPrueba(() => ahora, tieneZ: false);
        var cierre = new CierreJornadaService(calendario, turnos, new CierreService(ventas, new SqlCierreZDataSource(), emisor, sesion), sesion);
        var turno = turnos.Abrir(150m, 0m);

        Assert.Null(cierre.Cerrar(ahora.Date, turno, 150m, 0m, string.Empty));
        Assert.True(fuenteTurnos.GetById(turno.Id)!.Cuadra);
        Assert.Equal(EstadoJornadaCaja.Cerrada, cierre.Actual!.Estado);
        Assert.Equal(0, emisor.EmisionesZ);
        Assert.Throws<InvalidOperationException>(() => turnos.Abrir(50m, 0m));
    }

    private sealed class EmisorJornadaPrueba(Func<DateTime> ahora, bool tieneZ = true) : ASO_ADMINIS.Desktop.Services.Fiscal.IEmisorFiscal
    {
        public string Nombre => "Emisor jornada de prueba";
        public bool TieneReportesXZ => tieneZ;
        public bool EsFiscal => false;
        public Exception? Fallo { get; set; }
        public int EmisionesZ { get; private set; }
        public ASO_ADMINIS.Desktop.Services.Fiscal.ResumenFiscal? UltimoZ { get; private set; }
        public ASO_ADMINIS.Desktop.Services.Fiscal.EstadoEmisor ProbarConexion() => new(true, "Disponible", "SIM-JOR");
        public ASO_ADMINIS.Desktop.Services.Fiscal.ResultadoFiscal Emitir(Venta documento, Organizacion emisor) =>
            throw new NotSupportedException();
        public string TransmitirContingencia(Venta documento, Organizacion emisor, ASO_ADMINIS.Desktop.Services.Fiscal.ArchivoFiscalRecibido? escaneo = null) => throw new NotSupportedException();
        public ASO_ADMINIS.Desktop.Services.Fiscal.ResumenFiscal ReporteX(string caja) =>
            new(0, ahora(), 1, 50, 0, 0, 0, 0, 0, 0, 0, 50);
        public ASO_ADMINIS.Desktop.Services.Fiscal.ResumenFiscal ReporteZ(string caja)
        {
            if (Fallo is ASO_ADMINIS.Desktop.Services.Fiscal.EmisorFiscalException rechazado)
                throw rechazado;
            UltimoZ = ReporteX(caja) with { NumeroZ = ++EmisionesZ };
            if (Fallo is { } incierto)
                throw incierto;
            return UltimoZ;
        }
    }

    private sealed class ConfirmacionCasheaDePrueba<T> : IServicioDialogo
        where T : ASO_ADMINIS.Desktop.ViewModels.CrudEditorViewModelBase
    {
        public bool Aceptar { get; set; }
        public int Confirmaciones { get; private set; }

        public bool MostrarEditor(ASO_ADMINIS.Desktop.ViewModels.CrudEditorViewModelBase editor)
        {
            Assert.IsType<T>(editor);
            Assert.Equal("Aceptar", editor.TextoAccion);
            Assert.True(editor.MuestraCancelar);
            Confirmaciones++;
            return Aceptar;
        }

        public bool Confirmar(string titulo, string mensaje) => throw new NotSupportedException();
        public void Informar(string titulo, string mensaje) => throw new NotSupportedException();
    }

    private VentasService ServicioDeVentas(Caja? caja = null, Turno? turno = null,
        SqlOrdenCasheaDataSource? ordenesCashea = null, EmisorDePrueba? emisor = null)
    {
        var articulos = new SqlArticuloDataSource();
        var salidas = new SqlSalidaInventarioDataSource();
        var entradas = new SqlEntradaInventarioDataSource();
        var sesion = new SesionTotal { CajaActual = caja ?? bd.Caja };

        return new VentasService(new SqlVentaDataSource(), articulos, salidas, entradas,
                                 new InventarioService(articulos, entradas, salidas),
                                 sesion, emisor ?? new EmisorDePrueba(),
                                 organizacion: () => bd.Organizacion,
                                 turno: () => turno ?? bd.Turno, ordenesCashea: ordenesCashea);
    }

    private static Venta FacturaDe(int articuloId) => new()
    {
        TasaCambioUsada = 40m,
        ClienteRif = "V-11111111",
        ClienteNombre = "Cliente",
        ClienteDireccion = "Caracas",
        Lineas = [new VentaLinea
        {
            ArticuloId = articuloId, Descripcion = "x", PresentacionNombre = "pza", Factor = 1, Cantidad = 1,
            PrecioUnitarioUsd = 10m, Alicuota = TipoAlicuota.Exento
        }],
        Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 400m }]
    };
}
