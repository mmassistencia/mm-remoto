// MM Remoto: brand of MM Assistencia Tecnica. Kept in its own file so that a new
// RustDesk version only has to be merged where these names are used.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:url_launcher/url_launcher_string.dart';

class MM {
  MM._();

  static const Color azul = Color(0xFF0F62A8);
  static const Color azulClaro = Color(0xFF2F86CC);
  static const Color laranja = Color(0xFFF28A2E);
  static const Color verde = Color(0xFF1FA855);

  // light
  static const Color painel = Color(0xFFF4F7FB);
  static const Color texto = Color(0xFF1B2A3A);
  static const Color suaveClaro = Color(0xFF5A6B7D);
  static const Color linhaClaro = Color(0xFFDBE4EE);
  static const Color titulo = Color(0xFF12355B);
  static const Color iconeClaro = Color(0xFF8A99A8);

  // dark
  static const Color fundoEscuro = Color(0xFF121A23);
  static const Color painelEscuro = Color(0xFF1C2733);
  static const Color campoEscuro = Color(0xFF18222C);
  static const Color textoEscuro = Color(0xFFE4EBF3);
  static const Color suaveEscuro = Color(0xFFA3B1BF);
  static const Color linhaEscuro = Color(0xFF34434F);
  static const Color destaqueEscuro = Color(0xFF6DB3EC);
  static const Color iconeEscuro = Color(0xFF8FA0B0);

  static bool _escuro(BuildContext c) =>
      Theme.of(c).brightness == Brightness.dark;

  /// Blue for text, icons and thin marks: the brand blue is too dark on a dark background.
  static Color destaque(BuildContext c) => _escuro(c) ? destaqueEscuro : azul;
  static Color suave(BuildContext c) => _escuro(c) ? suaveEscuro : suaveClaro;
  static Color linha(BuildContext c) => _escuro(c) ? linhaEscuro : linhaClaro;
  static Color icone(BuildContext c) => _escuro(c) ? iconeEscuro : iconeClaro;

  static const String whatsapp = '(16) 99962-2334';
  static const String whatsappUrl = 'https://wa.me/5516999622334';
  static const String email = 'mateus@mmassistencia.com.br';
  static const String siteUrl = 'https://mmassistencia.com.br';
  static const String codigoUrl = 'https://github.com/mmassistencia/mm-remoto';
  static const String licencaUrl =
      'https://github.com/mmassistencia/mm-remoto/blob/mm-remoto/LICENCE';

  /// "2026-12-29 04:24" becomes "29/12/2026"; anything else is shown as it came.
  static String dataBr(String d) {
    final m = RegExp(r'^(\d{4})-(\d{2})-(\d{2})').firstMatch(d);
    return m == null ? d : '${m[3]}/${m[2]}/${m[1]}';
  }

  /// MM package number, written by the build into assets/mm_serie.txt ("0" = not a released build).
  static Future<String> serie() async {
    try {
      return (await rootBundle.loadString('assets/mm_serie.txt')).trim();
    } catch (_) {
      return '';
    }
  }
}

class _Link extends StatelessWidget {
  const _Link(this.texto, this.url, {this.tamanho = 14});

  final String texto;
  final String url;
  final double tamanho;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      onTap: () => launchUrlString(url),
      child: Text(
        texto,
        style: TextStyle(
            fontSize: tamanho,
            color: MM.destaque(context),
            decoration: TextDecoration.underline),
      ),
    );
  }
}

/// MM contacts, shown on the About page.
class MMContatos extends StatelessWidget {
  const MMContatos({Key? key}) : super(key: key);

  @override
  Widget build(BuildContext context) {
    return Wrap(
      spacing: 18,
      runSpacing: 8,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        ElevatedButton(
          style: ElevatedButton.styleFrom(
            elevation: 0,
            backgroundColor: MM.verde,
            foregroundColor: Colors.white,
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
          ),
          onPressed: () => launchUrlString(MM.whatsappUrl),
          child: const Text('WhatsApp ${MM.whatsapp}',
              style: TextStyle(fontSize: 14, fontWeight: FontWeight.w600)),
        ),
        const _Link(MM.email, 'mailto:${MM.email}'),
        const _Link('mmassistencia.com.br', MM.siteUrl),
      ],
    );
  }
}

/// Credit to RustDesk and the license. AGPL-3.0 requires it: do not remove.
class MMCredito extends StatelessWidget {
  const MMCredito({Key? key}) : super(key: key);

  @override
  Widget build(BuildContext context) {
    final estilo = TextStyle(fontSize: 12, color: MM.suave(context));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Divider(height: 1),
        const SizedBox(height: 10),
        SelectionArea(
          child: Text(
              'Baseado no RustDesk. Copyright © ${DateTime.now().year} Purslane Tech Pte. Ltd.',
              style: estilo),
        ),
        const SizedBox(height: 4),
        Wrap(
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            Text('Software livre, licença AGPL-3.0. ', style: estilo),
            const _Link('Código-fonte', MM.codigoUrl, tamanho: 12),
            Text(' · ', style: estilo),
            const _Link('Licença', MM.licencaUrl, tamanho: 12),
          ],
        ),
      ],
    );
  }
}
