using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Tests;

public sealed class RecetasVentaTests
{
    [Theory]
    [InlineData(TipoDocumentoVenta.Factura)]
    [InlineData(TipoDocumentoVenta.OrdenEntrega)]
    public void Ventas_muestra_la_mano_de_obra_solo_dentro_de_recetas(TipoDocumentoVenta tipo)
    {
        var escena = Escenario.Montar(new VentasEnMemoria());
        var conPrecioAnterior = escena.Articulos.GetById(Escenario.ServicioMezclaId)!.Clonar();
        conPrecioAnterior.PorcentajeManoObra = 30m;
        escena.Articulos.Update(conPrecioAnterior);
        var sinPrecio = escena.Articulos.Add(new Articulo
        {
            Codigo = "MO-AJUSTE", Descripcion = "Mano de obra de ajuste", Tipo = TipoArticulo.Servicio, PorcentajeManoObra = 25m
        });
        var fijo = escena.Articulos.Add(new Articulo
        {
            Codigo = "SRV-DIAG", Descripcion = "Diagnóstico", Tipo = TipoArticulo.Servicio, PrecioVenta = 10m
        });
        var catalogo = escena.Articulos.GetAll().ToList();
        var borrador = Escenario.Borrador();
        borrador.Tipo = tipo;
        var editor = new VentaEditorViewModel(borrador, catalogo, escena.Clientes, escena.Ventas, 40m);

        foreach (var trabajo in new[] { conPrecioAnterior, sinPrecio })
        {
            editor.Buscador.Texto = trabajo.Codigo;
            Assert.Empty(editor.Buscador.Resultados);
            editor.Buscador.Confirmar();
            Assert.Empty(editor.Lineas);
        }
        editor.Buscador.Texto = fijo.Codigo;
        Assert.Equal(fijo.Id, Assert.Single(editor.Buscador.Resultados).Articulo!.Id);
        var receta = new RecetaEditorViewModel(catalogo, false);
        Assert.Equal(new[] { sinPrecio.Id, conPrecioAnterior.Id }.Order(), receta.Servicios.Select(s => s.Id).Order());

        var error = Assert.Throws<InvalidOperationException>(() => borrador.EsOrdenEntrega
            ? escena.Ventas.RegistrarOrdenEntrega(borrador, 1) : escena.Ventas.EmitirFactura(borrador, 1));
        Assert.Contains("como parte de una receta", error.Message);
    }

    [Fact]
    public void Dos_recetas_y_un_material_suelto_conservan_sus_importes_y_devoluciones()
    {
        var ventas = new VentasEnMemoria();
        var escena = Escenario.Montar(ventas);
        var editor = Editor(escena);
        editor.PonerReceta(Receta(0.125m));
        editor.PonerReceta(Receta(0.75m));
        editor.AgregarArticulo(escena.Articulos.GetById(Escenario.AceiteId)!, 1m);

        var borrador = editor.ObtenerResultado();
        var trabajos = borrador.Lineas.Where(x => x.PorcentajeManoObra.HasValue).ToList();
        Assert.Equal(new[] { 7.50m, 45m }, trabajos.Select(x => x.PrecioUnitario));
        Assert.Equal(2, trabajos.Select(x => x.GrupoRecetaId).Distinct().Count());
        Assert.Single(borrador.Lineas, l => l.GrupoRecetaId is null && l.Cantidad == 1m);
        Assert.Equal(487.50m, borrador.Total);

        Pagar(borrador);
        var factura = escena.Ventas.EmitirFactura(borrador, 1);
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, factura.Lineas.Select(l => l.RenglonFactura));
        Assert.Equal(1.875m, Assert.Single(escena.Salidas.GetAll()).Lineas.Sum(l => l.Cantidad));
        var material = factura.Lineas[0];
        var notaMaterial = escena.Ventas.EmitirNotaCredito(factura, [(material, 0.125m)], "Material devuelto", 1);
        Assert.Equal(29m, notaMaterial.Total);
        Assert.Equal(0.125m, Assert.Single(escena.Entradas.GetAll(), e => e.Tipo == TipoEntrada.DevolucionVenta).Lineas.Sum(l => l.Cantidad));

        var manoObra = factura.Lineas[1];
        Assert.Throws<InvalidOperationException>(() => escena.Ventas.EmitirNotaCredito(factura, [(manoObra, 0.5m)], "Intento parcial", 1));
        var notaServicio = escena.Ventas.EmitirNotaCredito(factura, [(manoObra, 1m)], "Trabajo no realizado", 1);
        Assert.Equal(7.50m, notaServicio.Total);
        Assert.Single(escena.Entradas.GetAll(), e => e.Tipo == TipoEntrada.DevolucionVenta);
        Assert.Equal(45m, factura.Lineas[3].Monto);
        Assert.Throws<InvalidOperationException>(() => escena.Ventas.EmitirNotaCredito(factura, [(material, 0.125m)], "Ya devuelto", 1));
    }

    [Fact]
    public void La_mano_de_obra_se_calcula_antes_de_descuentos_y_el_precio_cambiado_exige_revision()
    {
        var emisor = new EmisorDePrueba();
        var escena = Escenario.Montar(new VentasEnMemoria(), emisor: emisor);
        var editor = Editor(escena);
        editor.PonerReceta(Receta(0.125m));
        editor.DescuentoGeneral = "10";
        var borrador = editor.ObtenerResultado();
        var manoObra = Assert.Single(borrador.Lineas, l => l.EsServicio);
        Assert.Equal(7.50m, manoObra.PrecioUnitario);
        Assert.Equal(6.75m, manoObra.Monto);
        Assert.Equal(22.50m, borrador.Lineas[0].Monto);
        Pagar(borrador);

        var actualizado = escena.Articulos.GetById(Escenario.AceiteId)!.Clonar();
        actualizado.PrecioVenta = 6m;
        escena.Articulos.Update(actualizado);
        Assert.Throws<PrecioRecetaCambioException>(() => escena.Ventas.EmitirFactura(borrador, 1));
        Assert.Equal(0, emisor.Emisiones);
        Assert.Empty(escena.Salidas.GetAll());
        editor.RefrescarArticulosRecetas();
        Assert.Equal(9m, Assert.Single(editor.ObtenerResultado().Lineas, l => l.EsServicio).PrecioUnitario);
    }

    [Theory]
    [InlineData(TipoDocumentoVenta.Factura)]
    [InlineData(TipoDocumentoVenta.OrdenEntrega)]
    public void Rechaza_cantidades_totales_sin_existencia(TipoDocumentoVenta tipo)
    {
        var escena = Escenario.Montar(new VentasEnMemoria());
        var editor = Editor(escena, tipo);
        editor.PonerReceta(Receta(12.5m));
        editor.PonerReceta(Receta(8m));
        var borrador = editor.ObtenerResultado();
        Pagar(borrador);
        var sinExistencia = Assert.Throws<InvalidOperationException>(() => borrador.EsOrdenEntrega
            ? escena.Ventas.RegistrarOrdenEntrega(borrador, 1) : escena.Ventas.EmitirFactura(borrador, 1));
        Assert.Contains("existencia", sinExistencia.Message);
        Assert.Empty(escena.Salidas.GetAll());
    }

    [Fact]
    public void La_orden_de_entrega_registra_la_receta_y_descarga_solo_los_materiales()
    {
        var emisor = new EmisorDePrueba();
        var escena = Escenario.Montar(new VentasEnMemoria(), emisor: emisor);
        var editor = Editor(escena, TipoDocumentoVenta.OrdenEntrega);
        editor.PonerReceta(Receta(0.125m));
        var borrador = editor.ObtenerResultado();
        Pagar(borrador);

        var orden = escena.Ventas.RegistrarOrdenEntrega(borrador, 1);
        Assert.True(orden.EsOrdenEntrega);
        Assert.StartsWith("ODE-", orden.Numero);
        Assert.Equal(32.50m, orden.Total);
        Assert.Equal(0m, orden.TotalIva);
        Assert.Equal(0, emisor.Emisiones);
        var material = Assert.Single(orden.Lineas, l => !l.EsServicio);
        var trabajo = Assert.Single(orden.Lineas, l => l.EsServicio);
        Assert.NotNull(trabajo.GrupoRecetaId);
        Assert.Equal(trabajo.GrupoRecetaId, material.GrupoRecetaId);
        Assert.Equal(7.50m, trabajo.Monto);
        var salida = Assert.Single(escena.Salidas.GetAll(), s => s.VentaId == orden.Id);
        var renglon = Assert.Single(salida.Lineas);
        Assert.Equal(Escenario.AceiteId, renglon.ArticuloId);
        Assert.Equal(0.125m, renglon.Cantidad);
        var comprobante = ComprobanteNoFiscal.De(orden, escena.OrganizacionActual, "", false);
        Assert.All(comprobante.Renglones, l => Assert.Contains(trabajo.NombreReceta, l.Descripcion));
    }

    [Fact]
    public void Una_factura_con_receta_puede_convertirse_en_orden_de_cortesia()
    {
        var escena = Escenario.Montar(new VentasEnMemoria());
        var editor = Editor(escena);
        var receta = Receta(0.125m);
        editor.PonerReceta(receta);
        var cortesia = new AccionVentaEditorViewModel(editor.ObtenerResultado(), escena.Ventas, descuentos: false)
        {
            Accion = "Cortesía", ConvertirAOrden = true, Todos = true, Motivo = "Demostración del servicio",
            TomarClave = () => Escenario.ClaveMaestra
        };
        cortesia.GuardarCommand.Execute(null);
        editor.AplicarAccion(Assert.IsType<Venta>(cortesia.Resultado));
        var grupo = Assert.IsType<Guid>(editor.Lineas[0].GrupoRecetaId);
        editor.PonerReceta(receta, grupo);

        var orden = escena.Ventas.RegistrarOrdenEntrega(editor.ObtenerResultado(), 1);
        Assert.True(orden.EsOrdenEntrega);
        Assert.True(orden.EsCortesiaCompleta);
        Assert.Equal(0m, orden.Total);
        Assert.NotNull(orden.CortesiaAutorizadaFecha);
        Assert.All(orden.Lineas, l => Assert.Equal(grupo, l.GrupoRecetaId));
        Assert.Equal(0.125m, Assert.Single(Assert.Single(escena.Salidas.GetAll()).Lineas).Cantidad);
    }

    [Fact]
    public void Un_cambio_de_porcentaje_deja_la_orden_cashea_confirmada_sin_emitir()
    {
        var emisor = new EmisorDePrueba();
        var ordenes = new FuenteEnMemoria<OrdenCashea>();
        var escena = Escenario.Montar(new VentasEnMemoria(), emisor: emisor, ordenesCashea: ordenes);
        var editor = Editor(escena);
        editor.PonerReceta(Receta(0.125m));
        var venta = editor.ObtenerResultado();
        venta.Pagos =
        [
            new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 10m },
            new VentaPago { Metodo = MetodoPago.Cashea, MontoBs = venta.Total - 10m, Referencia = "RECETA-1" }
        ];
        escena.Ventas.ConfirmarOrdenCashea(venta, 10m, venta.Total - 10m);

        var actualizado = escena.Articulos.GetById(Escenario.ServicioMezclaId)!.Clonar();
        actualizado.PorcentajeManoObra = 40m;
        escena.Articulos.Update(actualizado);
        Assert.Throws<PrecioRecetaCambioException>(() => escena.Ventas.EmitirOrdenCashea("RECETA-1", 1));
        Assert.Equal(EstadoOrdenCashea.InicialConfirmada, Assert.Single(ordenes.GetAll()).Estado);
        Assert.Equal(0, emisor.Emisiones);
        Assert.Empty(escena.Salidas.GetAll());
    }

    [Fact]
    public void El_buscador_de_recetas_lee_la_balanza_y_explica_el_precio_faltante()
    {
        var trabajo = new Articulo { Id = 1, Tipo = TipoArticulo.Servicio, Descripcion = "Preparación", PorcentajeManoObra = 30m };
        var material = new Articulo
        {
            Id = 2, Codigo = "ACEITE", Descripcion = "Aceite a granel", Unidad = UnidadMedida.Litro,
            CodigoBalanza = "123", Existencia = 0.0045m
        };
        var editor = new RecetaEditorViewModel([trabajo, material], false, etiquetas: new FormatoEtiqueta()) { Servicio = trabajo };
        var etiqueta = "200012300125";
        editor.Buscador.Texto = etiqueta + EtiquetaBalanza.CalcularDigito(etiqueta);
        editor.Buscador.Confirmar();

        var fila = Assert.Single(editor.Materiales);
        Assert.Equal(0.125m, fila.CantidadValor);
        Assert.Equal($"{0.0045m:0.0000} L", fila.Disponible);
        Assert.True(fila.FaltaExistencia);
        Assert.Equal("Sin precio", fila.Precio);
        editor.GuardarCommand.Execute(null);
        Assert.Contains("Configure el precio de venta de ACEITE", editor.ErrorValidacion);
        Assert.Null(editor.Resultado);
    }

    [Fact]
    public void La_misma_plantilla_sin_materiales_se_completa_por_separado_en_cada_documento()
    {
        var escena = Escenario.Montar(new VentasEnMemoria());
        var otroMaterial = escena.Articulos.Add(new Articulo
        {
            Codigo = "AD-1", Descripcion = "Aditivo para mezcla", Unidad = UnidadMedida.Pieza, PrecioVenta = 2m
        });
        escena.Entradas.Add(new EntradaInventario
        {
            Tipo = TipoEntrada.Ajuste, Estado = EstadoEntrada.Registrada,
            Lineas = [new EntradaInventarioLinea { ArticuloId = otroMaterial.Id, Cantidad = 3m }]
        });
        var factura = Editor(escena);
        var orden = Editor(escena, TipoDocumentoVenta.OrdenEntrega);
        var catalogo = escena.Articulos.GetAll().ToList();
        var aceite = catalogo.Single(a => a.Id == Escenario.AceiteId);
        var trabajo = catalogo.Single(a => a.Id == Escenario.ServicioMezclaId);
        var servicio = new RecetasVentaService(new FuenteEnMemoria<RecetaVenta>(), escena.Articulos, escena.Sesion);
        var plantilla = new RecetaVenta { Nombre = "Preparación a medida", ServicioId = trabajo.Id };
        Assert.Throws<InvalidOperationException>(() => servicio.Guardar(new RecetaVenta { Nombre = "Sin servicio" }));
        servicio.Guardar(plantilla);

        foreach (var (editor, material, cantidad, manoDeObra) in new[]
        {
            (factura, aceite, 0.125m, 7.50m),
            (orden, otroMaterial, 2m, 48m)
        })
        {
            var plantillas = servicio.Listar(soloActivas: true);
            var composicion = new RecetaEditorViewModel(catalogo, false, inicial: Assert.Single(plantillas));
            Assert.Equal(trabajo.Id, composicion.Servicio!.Id);
            Assert.Empty(composicion.Materiales);
            composicion.Buscador.Elegir(material, cantidad);
            composicion.GuardarCommand.Execute(null);
            editor.PonerReceta(Assert.IsType<RecetaVenta>(composicion.Resultado));

            var borrador = editor.ObtenerResultado();
            Pagar(borrador);
            var registrado = borrador.EsOrdenEntrega
                ? escena.Ventas.RegistrarOrdenEntrega(borrador, 1) : escena.Ventas.EmitirFactura(borrador, 1);
            Assert.Equal(material.Id, Assert.Single(registrado.Lineas, l => !l.EsServicio).ArticuloId);
            Assert.Equal(manoDeObra, Assert.Single(registrado.Lineas, l => l.EsServicio).Monto);
        }

        Assert.Empty(Assert.Single(servicio.Listar(soloActivas: true)).Materiales);
    }

    [Fact]
    public void Solo_quien_tiene_permiso_puede_configurar_la_mano_de_obra_o_guardar_plantillas()
    {
        var escena = Escenario.Montar(new VentasEnMemoria());
        var catalogo = escena.Articulos;
        var inventario = new InventarioService(catalogo, escena.Entradas, escena.Salidas);
        var trabajo = catalogo.GetById(Escenario.ServicioMezclaId)!.Clonar();
        trabajo.PrecioVenta = 0m;
        trabajo.PorcentajeManoObra = 120m;
        escena.Sesion.Negados.Add(Permisos.Servicios.ConfigurarManoObra);
        Assert.Throws<InvalidOperationException>(() => RecetasVentaService.GuardarServicio(trabajo, catalogo, inventario, escena.Sesion));
        escena.Sesion.Negados.Clear();
        RecetasVentaService.GuardarServicio(trabajo, catalogo, inventario, escena.Sesion);

        var plantillas = new FuenteEnMemoria<RecetaVenta>();
        var servicio = new RecetasVentaService(plantillas, catalogo, escena.Sesion);
        var receta = Receta(1.25m);
        escena.Sesion.Negados.Add(Permisos.Recetas.Administrar);
        Assert.Throws<InvalidOperationException>(() => servicio.Guardar(receta));
        escena.Sesion.Negados.Clear();
        servicio.Guardar(receta);
        Assert.Single(servicio.Listar(soloActivas: true));
        var composicion = new RecetaEditorViewModel(catalogo.GetAll().ToList(), false,
            inicial: Assert.Single(servicio.Listar(soloActivas: true)));
        Assert.Equal(1.25m, Assert.Single(composicion.Materiales).CantidadValor);
        Assert.Equal(120m, composicion.Servicio!.PorcentajeManoObra);
        receta.Activa = false;
        servicio.Guardar(receta);
        Assert.Empty(servicio.Listar(soloActivas: true));
    }

    private static VentaEditorViewModel Editor(Escenario.Montaje escena, TipoDocumentoVenta tipo = TipoDocumentoVenta.Factura)
    {
        var trabajo = escena.Articulos.GetById(Escenario.ServicioMezclaId)!.Clonar();
        trabajo.PrecioVenta = 0m;
        trabajo.PorcentajeManoObra = 30m;
        escena.Articulos.Update(trabajo);
        var editor = new VentaEditorViewModel(new Venta { Tipo = tipo }, escena.Articulos.GetAll().ToList(), escena.Clientes, escena.Ventas, 40m)
        {
            ClienteRif = "V-11111111", ClienteNombre = "Cliente de prueba", ClienteDireccion = "Caracas"
        };
        return editor;
    }

    private static RecetaVenta Receta(decimal litros) => new()
    {
        Nombre = "Preparación de aceite",
        ServicioId = Escenario.ServicioMezclaId,
        Materiales = [new MaterialRecetaVenta { ArticuloId = Escenario.AceiteId, Cantidad = litros }]
    };

    private static void Pagar(Venta venta) =>
        venta.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = venta.Total }];
}

[Collection("SQL")]
public sealed class RecetasVentaSqlTests(BaseTemporal bd)
{
    [FactSql]
    public void Guarda_y_edita_una_plantilla_activa_sin_materiales()
    {
        using var unidad = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
        var articulos = new SqlArticuloDataSource();
        var sufijo = Guid.NewGuid().ToString("N")[..12];
        var trabajo = articulos.Add(new Articulo
        {
            Codigo = "MO-" + sufijo, Descripcion = "Preparación a medida",
            Tipo = TipoArticulo.Servicio, PorcentajeManoObra = 30m
        });
        var servicio = new RecetasVentaService(new SqlRecetaVentaDataSource(), articulos, new SesionTotal());
        var nuevo = new RecetaEditorViewModel([trabajo], true, guardar: servicio.Guardar)
        {
            Nombre = "Preparación " + sufijo, Servicio = trabajo
        };
        nuevo.GuardarCommand.Execute(null);
        Assert.Null(nuevo.ErrorValidacion);
        var id = Assert.IsType<RecetaVenta>(nuevo.Resultado).Id;

        var guardada = Assert.Single(servicio.Listar(soloActivas: true), r => r.Id == id);
        Assert.Equal(bd.Organizacion.Id, guardada.OrganizacionId);
        Assert.Equal(trabajo.Id, guardada.ServicioId);
        Assert.Empty(guardada.Materiales);
        var edicion = new RecetaEditorViewModel([trabajo], true, inicial: guardada, guardar: servicio.Guardar)
        {
            Nombre = "Preparación variable " + sufijo
        };
        edicion.GuardarCommand.Execute(null);
        Assert.Null(edicion.ErrorValidacion);
        var actualizada = Assert.Single(servicio.Listar(soloActivas: true), r => r.Id == id);
        Assert.Equal(edicion.Nombre, actualizada.Nombre);
        Assert.Equal(trabajo.Id, actualizada.ServicioId);
        Assert.Empty(actualizada.Materiales);
    }

    [FactSql]
    public void Persiste_la_plantilla_y_la_cantidad_fraccionaria_con_el_ambito_de_la_organizacion()
    {
        Assert.NotNull(bd.Organizacion);
        using var unidad = UnidadDeTrabajo.Usar(new UnidadDeTrabajoSql());
        var articulos = new SqlArticuloDataSource();
        var id = Guid.NewGuid().ToString("N")[..12];
        var trabajo = articulos.Add(new Articulo { Codigo = "MO-" + id, Descripcion = "Preparación a la medida",
            Tipo = TipoArticulo.Servicio, PorcentajeManoObra = 30m, Activo = true });
        var material = articulos.Add(new Articulo { Codigo = "GR-" + id, Descripcion = "Material por litro",
            Unidad = UnidadMedida.Litro, PrecioVenta = 4m, Activo = true });
        var servicio = new RecetasVentaService(new SqlRecetaVentaDataSource(), articulos, new SesionTotal());
        var receta = new RecetaVenta
        {
            Nombre = "Plantilla " + id, ServicioId = trabajo.Id,
            Materiales = [new MaterialRecetaVenta { ArticuloId = material.Id, Cantidad = 0.125m }]
        };
        servicio.Guardar(receta);
        var guardada = Assert.Single(servicio.Listar(soloActivas: true), r => r.Id == receta.Id);
        Assert.Equal(bd.Organizacion.Id, guardada.OrganizacionId);
        Assert.Equal(0.125m, Assert.Single(guardada.Materiales).Cantidad);
        guardada.Materiales = [new() { ArticuloId = material.Id, Cantidad = 0.25m }];
        servicio.Guardar(guardada);
        Assert.Equal(0.25m, Assert.Single(Assert.Single(servicio.Listar(soloActivas: true), r => r.Id == receta.Id).Materiales).Cantidad);
    }
}
