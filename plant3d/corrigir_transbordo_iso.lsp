;;; corrigir_transbordo_iso.lsp  (06/11/2026, PRJ0001 linha 700-ARS-001 em A3)
;;; O IsoGen, quando a LISTA DE MATERIAIS de uma folha é alta (descrições longas, 9 linhas), joga as últimas linhas da
;;; LISTA DE CORTE numa tabela solta na posição da folha SEGUINTE do espaço do modelo, sem layout: não sai no PDF.
;;; AllowOverflow, TableArea e RelativeWidth do IsoConfig não mudaram isso no Plant 2027 (ensaiado).
;;; Correção: em cada folha com transbordo, aperta a margem vertical das células da lista de materiais o necessário
;;; (a borda do A3 está no topo da área de tabelas: não dá para subir), encosta a lista de corte embaixo, acrescenta as
;;; linhas transbordadas no fim dela (mesmo formato da linha de cima) e apaga a tabela solta.
;;; Roda num AutoCAD/Plant COMPLETO (usa ActiveX): abre o DWG em segundo plano (vla-open), não troca o desenho ativo.
;;; Uso: (load ".../corrigir_transbordo_iso.lsp") (pag-transbordo "C:/.../700-ARS-001.dwg" "C:/.../log.txt")
;;;      A1: DEPOIS do load (o load volta ao A3), (setq pag-tr-base 108.894) = fundo da TableArea do estilo (A3 = 77).
;;;      O passo entre folhas é medido nas próprias tabelas.
;;; Saída no log: uma linha por transbordo corrigido e "PAGTRANSB|FIM|<n>". Não mexe se a subida passar de MAXSUBIDA.
(vl-load-com)
(setq pag-tr-passo 425.0 pag-tr-base 77.0 pag-tr-maxsubida 12.0)

(defun pag-tr-titulo (tb) (strcase (vl-string-trim " " (vla-gettext tb 0 0))))
(defun pag-tr-xy (tb / p) (setq p (vlax-safearray->list (vlax-variant-value (vla-get-insertionpoint tb)))) (list (car p) (cadr p)))

(defun pag-transbordo (arq log / docs doc f n res)
  (setq docs (vla-get-documents (vlax-get-acad-object))
        doc (vla-open docs arq :vlax-false)
        f (open log "w") n 0)
  ;; fecha o desenho mesmo com erro (sem salvar se der erro)
  (setq res (vl-catch-all-apply (function pag-tr-corrigir) (list doc f)))
  (if (vl-catch-all-error-p res)
    (progn (write-line (strcat "PAGTRANSB|ERRO|" (vl-catch-all-error-message res)) f) (vla-close doc :vlax-false))
    (progn (setq n res) (if (> n 0) (vla-save doc)) (vla-close doc :vlax-false)))
  (write-line (strcat "PAGTRANSB|FIM|" (itoa n)) f)
  (close f)
  n)

(defun pag-tr-corrigir (doc f / ms tabs t1 xy n cortes boms ant bom k hr falta m0 dm m1 yb r c nc xs dif)
  (setq ms (vla-get-modelspace doc) tabs '() n 0)
  (vlax-for o ms (if (= (vla-get-objectname o) "AcDbTable") (setq tabs (cons o tabs))))
  (setq cortes (vl-remove-if-not (function (lambda (t1) (= (pag-tr-titulo t1) "LISTA DE CORTE"))) tabs)
        boms (vl-remove-if-not (function (lambda (t1) (= (pag-tr-titulo t1) "LISTA DE MATERIAIS"))) tabs))
  ;; passo entre folhas no espaço do modelo = menor distância entre os x das listas de materiais (A3 425; A1 outro)
  (setq xs (vl-sort (mapcar (function (lambda (b) (car (pag-tr-xy b)))) boms) (function <)) dif nil)
  (while (cdr xs) (if (> (- (cadr xs) (car xs)) 1.0) (setq dif (if dif (min dif (- (cadr xs) (car xs))) (- (cadr xs) (car xs))))) (setq xs (cdr xs)))
  (if dif (setq pag-tr-passo dif))
  (write-line (strcat "PAGTRANSB|PASSO|" (rtos pag-tr-passo 2 1) "|BASE|" (rtos pag-tr-base 2 1)) f)
  ;; posição de cada tabela lida ANTES de mexer (as tabelas soltas são apagadas no caminho)
  (setq cortes (mapcar (function (lambda (t1) (cons t1 (pag-tr-xy t1)))) cortes))
  (foreach par cortes
    (setq t1 (car par) xy (cdr par))
    ;; transbordo = lista de corte sem lista de materiais na mesma folha (mesmo x)
    (if (not (vl-some (function (lambda (b) (< (abs (- (car (pag-tr-xy b)) (car xy))) 1.0))) boms))
      (progn
        (setq ant (vl-some (function (lambda (p1) (if (and (not (vlax-erased-p (car p1))) (< (abs (- (cadr p1) (- (car xy) pag-tr-passo))) 1.0)) (car p1)))) cortes)
              bom (vl-some (function (lambda (b) (if (< (abs (- (car (pag-tr-xy b)) (- (car xy) pag-tr-passo))) 1.0) b))) boms))
        (if (and ant bom)
          (progn
            ;; A borda superior da folha A3 coincide com o topo da área de tabelas (282): NÃO dá para subir (06/11, a 1a
            ;; versão subia e o título cruzava a margem). Em vez disso, aperta a margem vertical das células da lista de
            ;; materiais DESTA folha o necessário e encosta a lista de corte embaixo dela.
            (setq k (- (vla-get-rows t1) 2)                       ; linhas de dados (0 = título, 1 = cabeçalho)
                  hr (vla-getrowheight ant (1- (vla-get-rows ant)))
                  falta (- (+ pag-tr-base 0.5) (- (cadr (pag-tr-xy ant)) (vla-get-height ant) (* k hr)))
                  m0 (vla-get-vertcellmargin bom)
                  dm (if (> falta 0.0) (/ falta (* 2.0 (vla-get-rows bom))) 0.0)
                  m1 (- m0 dm 0.05))
            (if (< m1 (* 0.4 m0))
              (write-line (strcat "PAGTRANSB|PULADO|x=" (rtos (car xy) 2 1) "|faltam " (rtos falta 2 1) " mm: margem ficaria "
                                  (rtos m1 2 2) " (era " (rtos m0 2 2) ")") f)
              (progn
                (if (> falta 0.0)
                  (progn (vla-put-vertcellmargin bom m1)
                         ;; o IsoGen grava a altura de cada linha: só a margem não muda nada; altura = mínima do conteúdo
                         (setq r 0) (repeat (vla-get-rows bom) (vla-setrowheight bom r (vla-getminimumrowheight bom r)) (setq r (1+ r)))
                         (vla-recomputetableblock bom :vlax-true)
                         ;; lista de corte encostada embaixo da de materiais (como o IsoGen põe)
                         (setq yb (- (cadr (pag-tr-xy bom)) (vla-get-height bom)))
                         (vla-move ant (vlax-3d-point 0 (cadr (pag-tr-xy ant)) 0) (vlax-3d-point 0 yb 0))))
                (setq r (vla-get-rows ant))
                (vla-insertrows ant r hr k)
                (setq c 0)
                (repeat k
                  (setq nc 0)
                  (repeat (vla-get-columns ant)
                    ;; mesmo formato da linha de cima (alinhamento, altura e estilo do texto)
                    (vla-setcellalignment ant (+ r c) nc (vla-getcellalignment ant (1- r) nc))
                    (vla-setcelltextheight ant (+ r c) nc (vla-getcelltextheight ant (1- r) nc))
                    (vla-setcelltextstyle ant (+ r c) nc (vla-getcelltextstyle ant (1- r) nc))
                    (vla-settext ant (+ r c) nc (vla-gettext t1 (+ 2 c) nc))
                    (setq nc (1+ nc)))
                  (setq c (1+ c)))
                (vla-recomputetableblock ant :vlax-true)
                (write-line (strcat "PAGTRANSB|OK|x=" (rtos (car xy) 2 1) "|linhas " (itoa k) "|margem " (rtos m0 2 2) "->"
                                    (rtos (if (> falta 0.0) m1 m0) 2 2) "|fundo da lista de corte "
                                    (rtos (- (cadr (pag-tr-xy ant)) (vla-get-height ant)) 2 1) " (limite " (rtos pag-tr-base 2 1)
                                    ")|1a: " (vla-gettext t1 2 0) " " (vla-gettext t1 2 1)) f)
                (vla-delete t1)
                (setq n (1+ n)))))
          (write-line (strcat "PAGTRANSB|SEM_FOLHA_ANTERIOR|x=" (rtos (car xy) 2 1)) f)))))
  n)
