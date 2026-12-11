-- SPDX-License-Identifier: AGPL-3.0-or-later
-- Toglie dal database di sviluppo gli account di prova e tutto ciò che ne dipende.
--
-- CRITERIO UNICO: l'email dell'account finisce per «@esempio.it» (li crea solo `uniqueEmail` degli E2E).
-- Una riga che non è di un account di prova non si cancella mai. Un account di prova che compare come
-- curatore o come attore su una riga altrui si azzera (`NULL`), la riga resta.
--
-- Si lancia con deploy/pulizia/pulisci-prove.sh (o `make pulisci-prove`), che fa anche la copia di sicurezza
-- e toglie i file rimasti senza riga. Variabile psql: `prova` = on|off (predefinito off).
--   prova=on : calcola e stampa i conteggi e NON scrive niente (la transazione è di sola lettura dopo i calcoli).
--   prova=off: cancella e, se i conteggi delle righe da conservare sono cambiati, si annulla da sola.
--
-- Le tabelle vengono dalle chiavi esterne vere (pg_constraint) più le colonne uuid senza chiave
-- (staff_actions, InvitedById…): il controllo «colonne note» qui sotto rifiuta di partire se ne compare una nuova.
\set ON_ERROR_STOP on
\if :{?prova}
\else
  \set prova off
\endif

begin;

do $$
begin
  if current_database() not in ('limbas_dev', 'limbas_copia_prova') then
    raise exception 'Rifiuto di partire: il database è %, non limbas_dev.', current_database();
  end if;
end $$;

-- Ogni colonna uuid (tranne Id) deve essere una di quelle che questo script conosce: una tabella nuova che
-- punta a utenti, proposte, registrazioni o unità farebbe lasciare righe orfane o cancellarne troppe.
do $$
declare ignote text;
begin
  select string_agg(table_name || '.' || column_name, ', ' order by table_name, column_name) into ignote
  from information_schema.columns
  where table_schema = 'limbas' and data_type = 'uuid' and column_name <> 'Id'
    and table_name || '.' || column_name <> all (array[
      -- chiavi esterne (pg_constraint)
      'course_cards.UnitId','course_cards.WordUnitId','course_choices.ChosenById','course_choices.ProposalId','course_choices.UnitId',
      'course_fields.CardId','culture_items.AuthorId','culture_items.DecidedBy','culture_items.SubmittedBy','culture_reports.ClosedById','culture_reports.ReporterId',
      'curators.UserId','external_logins.UserId','login_tokens.UserId','project_sections.ProjectId',
      'proposal_events.ActorId','proposal_events.ProposalId','proposal_forms.ProposalId','proposals.AuthorId','proposals.CuratorId',
      'proposals.OriginalProposalId','proposals.UnitId','recordings.AuthorId','recordings.ProposalId','recordings.SubmittedProposalId',
      'reports.ProposalId','reports.RecordingId','reports.ReporterId','saying_details.ProposalId','sessions.UserId','word_details.ProposalId',
      'skips.UnitId','skips.UserId','supports.ProposalId','supports.UserId','unit_keys.ProjectId','unit_keys.UnitId','units.ProjectId',
      -- riferimenti senza chiave esterna
      'book_permissions.RegisteredById','curator_invitations.AcceptedById','curator_invitations.InvitedById','curators.InvitedById',
      'recordings.DecidedById','reports.ClosedById','staff_actions.ActorId','staff_actions.InvitationId','staff_actions.ProposalId',
      'staff_actions.RecordingId','staff_actions.TargetUserId']);
  if ignote is not null then
    raise exception 'Colonne uuid che lo script di pulizia non conosce: %. Aggiornare deploy/pulizia/pulisci-prove.sql.', ignote;
  end if;
end $$;

-- ---------------------------------------------------------------- Che cosa si cancella (insiemi d_<tabella>)
create temp table d_users as
  select "Id" from limbas.users where "NormalizedEmail" like '%@esempio.it';

create temp table d_proposals as
  select "Id" from limbas.proposals where "AuthorId" in (select "Id" from d_users);

create temp table d_recordings as
  select "Id" from limbas.recordings where "AuthorId" in (select "Id" from d_users);

create temp table d_reports as
  select "Id" from limbas.reports where "ReporterId" in (select "Id" from d_users);

-- «Cultura»: i contributi (poesie, filastrocche…) di un account di prova, con le loro righe, argomenti e segnalazioni, e gli autori che restano
-- senza nessun elemento (quelli dei file hanno sempre i loro). Gli elementi dei file non si toccano mai.
create temp table d_culture_items as
  select "Id" from limbas.culture_items where "SubmittedBy" in (select "Id" from d_users);
create temp table d_culture_lines as
  select "ItemId", "Role", "Position" from limbas.culture_lines where "ItemId" in (select "Id" from d_culture_items);
create temp table d_culture_item_topics as
  select "ItemId", "Topic" from limbas.culture_item_topics where "ItemId" in (select "Id" from d_culture_items);
create temp table d_culture_figures as
  select "ItemId", "Position" from limbas.culture_figures where "ItemId" in (select "Id" from d_culture_items);
create temp table d_culture_figure_words as
  select "ItemId", "FigurePosition", "Position" from limbas.culture_figure_words where "ItemId" in (select "Id" from d_culture_items);
create temp table d_culture_reports as
  select "Id" from limbas.culture_reports where "ReporterId" in (select "Id" from d_users) or "ItemId" in (select "Id" from d_culture_items);
create temp table d_culture_authors as
  select a."Id" from limbas.culture_authors a
  where exists (select 1 from limbas.culture_items i where i."AuthorId" = a."Id" and i."Id" in (select "Id" from d_culture_items))
    and not exists (select 1 from limbas.culture_items i where i."AuthorId" = a."Id" and i."Id" not in (select "Id" from d_culture_items));

create temp table d_curator_invitations as
  select "Id" from limbas.curator_invitations where lower(btrim("Email")) like '%@esempio.it';

-- Unità di proverbi e frasi create da un test («[ESEMPIO]…») e parole aggiunte da una persona («Aggiungi una parola»)
-- che restano senza proposte (e senza scheda del corso).
create temp table d_units as
  select u."Id" from limbas.units u join limbas.projects p on p."Id" = u."ProjectId"
  where ((p."Slug" in ('proverbi', 'frasi') and u."Text" like '[ESEMPIO]%') or u."AddedByPeople")
    and not exists (select 1 from limbas.proposals x where x."UnitId" = u."Id" and x."Id" not in (select "Id" from d_proposals))
    and not exists (select 1 from limbas.course_cards c where c."UnitId" = u."Id" or c."WordUnitId" = u."Id");

create temp table d_unit_keys as select "Id" from limbas.unit_keys where "UnitId" in (select "Id" from d_units);
create temp table d_skips as
  select "Id" from limbas.skips where "UserId" in (select "Id" from d_users) or "UnitId" in (select "Id" from d_units);
create temp table d_course_choices as
  select "UnitId", "LanguageCode" from limbas.course_choices
  where "ChosenById" in (select "Id" from d_users) or "ProposalId" in (select "Id" from d_proposals) or "UnitId" in (select "Id" from d_units);
create temp table d_supports as
  select "ProposalId", "UserId" from limbas.supports where "UserId" in (select "Id" from d_users) or "ProposalId" in (select "Id" from d_proposals);
create temp table d_proposal_events as
  select "Id" from limbas.proposal_events where "ProposalId" in (select "Id" from d_proposals);
create temp table d_proposal_forms as
  select "ProposalId", "Key" from limbas.proposal_forms where "ProposalId" in (select "Id" from d_proposals);
create temp table d_saying_details as
  select "ProposalId" from limbas.saying_details where "ProposalId" in (select "Id" from d_proposals);
create temp table d_word_details as
  select "ProposalId" from limbas.word_details where "ProposalId" in (select "Id" from d_proposals);
create temp table d_curators as
  select "UserId", "LanguageCode" from limbas.curators where "UserId" in (select "Id" from d_users);
create temp table d_sessions as select "Id" from limbas.sessions where "UserId" in (select "Id" from d_users);
create temp table d_login_tokens as select "Id" from limbas.login_tokens where "UserId" in (select "Id" from d_users);
create temp table d_external_logins as select "Id" from limbas.external_logins where "UserId" in (select "Id" from d_users);

-- Il registro dello staff: le righe fatte da un account di prova o su di lui, e quelle su proposte, registrazioni
-- e inviti che spariscono. Le altre (per esempio i permessi dei libri) non si toccano.
create temp table d_staff_actions as
  select "Id" from limbas.staff_actions
  where "ActorId" in (select "Id" from d_users) or "TargetUserId" in (select "Id" from d_users)
     or "ProposalId" in (select "Id" from d_proposals) or "RecordingId" in (select "Id" from d_recordings)
     or "InvitationId" in (select "Id" from d_curator_invitations);

-- Riferimenti a un account di prova su righe che restano: si azzerano (colonne che ammettono NULL).
create temp table z_proposals_curatore as
  select "Id" from limbas.proposals where "CuratorId" in (select "Id" from d_users) and "Id" not in (select "Id" from d_proposals);
create temp table z_proposal_events_attore as
  select "Id" from limbas.proposal_events where "ActorId" in (select "Id" from d_users) and "Id" not in (select "Id" from d_proposal_events);
create temp table z_curators_invitante as
  select "UserId", "LanguageCode" from limbas.curators
  where "InvitedById" in (select "Id" from d_users) and ("UserId", "LanguageCode") not in (select "UserId", "LanguageCode" from d_curators);
create temp table z_recordings_decisore as
  select "Id" from limbas.recordings where "DecidedById" in (select "Id" from d_users) and "Id" not in (select "Id" from d_recordings);
create temp table z_reports_chiusore as
  select "Id" from limbas.reports where "ClosedById" in (select "Id" from d_users) and "Id" not in (select "Id" from d_reports);
create temp table z_culture_items_decisore as
  select "Id" from limbas.culture_items where "DecidedBy" in (select "Id" from d_users) and "Id" not in (select "Id" from d_culture_items);
create temp table z_culture_reports_chiusore as
  select "Id" from limbas.culture_reports where "ClosedById" in (select "Id" from d_users) and "Id" not in (select "Id" from d_culture_reports);
create temp table z_invitations_accettante as
  select "Id" from limbas.curator_invitations where "AcceptedById" in (select "Id" from d_users) and "Id" not in (select "Id" from d_curator_invitations);

-- Righe di altri che dipendono da una proposta o da una registrazione di prova (e non si possono azzerare): ci si ferma,
-- una registrazione o una segnalazione di una persona vera non si cancella per far posto a una proposta di prova.
do $$
declare bloccanti text;
begin
  select string_agg(motivo || ' (' || n || ')', '; ') into bloccanti from (
    select 'proposte altrui che hanno come originale una proposta di prova' motivo, count(*) n from limbas.proposals
      where "OriginalProposalId" in (select "Id" from d_proposals) and "Id" not in (select "Id" from d_proposals)
    union all select 'registrazioni altrui su proposte di prova', count(*) from limbas.recordings
      where ("ProposalId" in (select "Id" from d_proposals) or "SubmittedProposalId" in (select "Id" from d_proposals))
        and "Id" not in (select "Id" from d_recordings)
    union all select 'segnalazioni altrui su proposte o registrazioni di prova', count(*) from limbas.reports
      where ("ProposalId" in (select "Id" from d_proposals) or "RecordingId" in (select "Id" from d_recordings))
        and "Id" not in (select "Id" from d_reports)
    union all select 'segnalazioni altrui su contributi di Cultura di prova', count(*) from limbas.culture_reports
      where "ItemId" in (select "Id" from d_culture_items) and "ReporterId" not in (select "Id" from d_users)
    union all select 'scelte del corso di altri su proposte di prova', count(*) from limbas.course_choices
      where "ProposalId" in (select "Id" from d_proposals) and ("UnitId", "LanguageCode") not in (select "UnitId", "LanguageCode" from d_course_choices)
    union all select 'inviti con email non di prova fatti da un account di prova', count(*) from limbas.curator_invitations
      where "InvitedById" in (select "Id" from d_users) and "Id" not in (select "Id" from d_curator_invitations)
    union all select 'permessi dei libri registrati da un account di prova', count(*) from limbas.book_permissions
      where "RegisteredById" in (select "Id" from d_users)
  ) q where n > 0;
  if bloccanti is not null then
    raise exception 'Non cancello: ci sono righe che non sono di prova e dipendono da un account di prova: %.', bloccanti;
  end if;
end $$;

\echo
\echo === Righe da cancellare (insiemi d_*) e riferimenti da azzerare (z_*) ===
select nome as "insieme", righe from (
  select table_name as nome, (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from pg_temp.%I', table_name), false, true, '')))[1]::text::int as righe
  from information_schema.tables where table_schema like 'pg_temp%' and table_name ~ '^[dz]_'
) q order by nome;

-- ---------------------------------------------------------------- Righe da conservare: quante sono prima
create temp table n_vuoto (x int);
create temp table controllo (tabella text primary key, prima bigint not null);
do $$
declare t text; ins text;
begin
  for t in select table_name from information_schema.tables
           where table_schema = 'limbas' and table_type = 'BASE TABLE' and table_name <> '__ef_migrations' loop
    execute format('insert into controllo select %L, (select count(*) from limbas.%I) - (select count(*) from pg_temp.%I)', t, t,
                   case when to_regclass('pg_temp.d_' || t) is not null then 'd_' || t else 'n_vuoto' end);
  end loop;
end $$;

-- Gruppi che il contratto elenca per nome: devono restare identici (stesso conteggio con la stessa domanda, prima e dopo).
create temp view v_nominati as
  select 'proposte senza autore' as nome, count(*) as n from limbas.proposals where "AuthorId" is null
  union all select 'proposte di claudio@prova.limbas', count(*) from limbas.proposals p join limbas.users u on u."Id" = p."AuthorId" where u."NormalizedEmail" = 'claudio@prova.limbas'
  union all select 'account non @esempio.it (anonimi esclusi)', count(*) from limbas.users where "NormalizedEmail" not like '%@esempio.it' and "NormalizedEmail" not like '%@anonimo.invalid'
  union all select 'account @anonimo.invalid', count(*) from limbas.users where "NormalizedEmail" like '%@anonimo.invalid'
  union all select 'registrazioni con file di account non di prova', count(*) from limbas.recordings
    where "FileName" is not null and ("AuthorId" is null or "AuthorId" not in (select "Id" from d_users));
create temp table controllo_nominati as select nome, n as prima from v_nominati;

\if :prova
  -- Prova: niente si scrive. Dopo i calcoli la transazione diventa di sola lettura, e finisce con ROLLBACK.
  set transaction read only;
  \echo
  \echo === PROVA: non è stato cancellato niente. Righe che resterebbero (e che dopo devono essere identiche): ===
  select tabella, prima as "restano" from controllo order by tabella;
  select nome, prima as "restano" from controllo_nominati order by nome;
  rollback;
\else
  -- Registro dello staff: accetta solo aggiunte, e questa è l'unica pulizia che lo tocca (dentro la transazione).
  alter table limbas.staff_actions disable trigger staff_actions_append_only;
  delete from limbas.staff_actions t using d_staff_actions d where t."Id" = d."Id";
  alter table limbas.staff_actions enable trigger staff_actions_append_only;

  update limbas.proposals t set "CuratorId" = null from z_proposals_curatore z where t."Id" = z."Id";
  update limbas.proposal_events t set "ActorId" = null from z_proposal_events_attore z where t."Id" = z."Id";
  update limbas.curators t set "InvitedById" = null from z_curators_invitante z where t."UserId" = z."UserId" and t."LanguageCode" = z."LanguageCode";
  update limbas.recordings t set "DecidedById" = null from z_recordings_decisore z where t."Id" = z."Id";
  update limbas.reports t set "ClosedById" = null from z_reports_chiusore z where t."Id" = z."Id";
  update limbas.curator_invitations t set "AcceptedById" = null from z_invitations_accettante z where t."Id" = z."Id";
  update limbas.culture_items t set "DecidedBy" = null from z_culture_items_decisore z where t."Id" = z."Id";
  update limbas.culture_reports t set "ClosedById" = null from z_culture_reports_chiusore z where t."Id" = z."Id";

  delete from limbas.culture_reports t using d_culture_reports d where t."Id" = d."Id";
  delete from limbas.culture_figure_words t using d_culture_figure_words d where t."ItemId" = d."ItemId" and t."FigurePosition" = d."FigurePosition" and t."Position" = d."Position";
  delete from limbas.culture_figures t using d_culture_figures d where t."ItemId" = d."ItemId" and t."Position" = d."Position";
  delete from limbas.culture_item_topics t using d_culture_item_topics d where t."ItemId" = d."ItemId" and t."Topic" = d."Topic";
  delete from limbas.culture_lines t using d_culture_lines d where t."ItemId" = d."ItemId" and t."Role" = d."Role" and t."Position" = d."Position";
  delete from limbas.culture_items t using d_culture_items d where t."Id" = d."Id";
  delete from limbas.culture_authors t using d_culture_authors d where t."Id" = d."Id";

  delete from limbas.reports t using d_reports d where t."Id" = d."Id";
  delete from limbas.recordings t using d_recordings d where t."Id" = d."Id";
  delete from limbas.supports t using d_supports d where t."ProposalId" = d."ProposalId" and t."UserId" = d."UserId";
  delete from limbas.course_choices t using d_course_choices d where t."UnitId" = d."UnitId" and t."LanguageCode" = d."LanguageCode";
  delete from limbas.proposal_events t using d_proposal_events d where t."Id" = d."Id";
  delete from limbas.proposal_forms t using d_proposal_forms d where t."ProposalId" = d."ProposalId" and t."Key" = d."Key";
  delete from limbas.saying_details t using d_saying_details d where t."ProposalId" = d."ProposalId";
  delete from limbas.word_details t using d_word_details d where t."ProposalId" = d."ProposalId";
  delete from limbas.proposals t using d_proposals d where t."Id" = d."Id";
  delete from limbas.skips t using d_skips d where t."Id" = d."Id";
  delete from limbas.unit_keys t using d_unit_keys d where t."Id" = d."Id";
  delete from limbas.units t using d_units d where t."Id" = d."Id";
  delete from limbas.curators t using d_curators d where t."UserId" = d."UserId" and t."LanguageCode" = d."LanguageCode";
  delete from limbas.curator_invitations t using d_curator_invitations d where t."Id" = d."Id";
  delete from limbas.sessions t using d_sessions d where t."Id" = d."Id";
  delete from limbas.login_tokens t using d_login_tokens d where t."Id" = d."Id";
  delete from limbas.external_logins t using d_external_logins d where t."Id" = d."Id";
  delete from limbas.users t using d_users d where t."Id" = d."Id";

  -- Controllo: ogni tabella ha esattamente le righe di prima meno quelle cancellate di proposito, e i gruppi
  -- nominati sono identici. Altrimenti la transazione si annulla da sola.
  do $$
  declare t text; ora bigint; diversi text := '';
  begin
    for t in select tabella from controllo order by tabella loop
      execute format('select count(*) from limbas.%I', t) into ora;
      if ora <> (select prima from controllo where tabella = t) then
        diversi := diversi || format(' %s: prima %s, ora %s;', t, (select prima from controllo where tabella = t), ora);
      end if;
    end loop;
    select diversi || coalesce(string_agg(format(' %s: prima %s, ora %s;', c.nome, c.prima, v.n), ''), '') into diversi
    from controllo_nominati c join v_nominati v using (nome) where c.prima <> v.n;
    if diversi <> '' then
      raise exception 'Annullato: i conteggi delle righe da conservare sono cambiati:%', diversi;
    end if;
  end $$;

  \echo
  \echo === Fatto: righe che restano (identiche a prima, controllate) ===
  select tabella, prima as "restano" from controllo order by tabella;
  select nome, prima as "restano" from controllo_nominati order by nome;
  commit;
\endif
