create table if not exists members(id int primary key, name text not null, specialty text not null);
create table if not exists cards(
 id text primary key, title text not null, module text not null, owner int references members not null,
 status text not null, priority text not null, deadline date not null, estimate int check(estimate>0),
 spent numeric check(spent>=0), version int default 1, deleted boolean default false);
create table if not exists moves(
 seq bigserial primary key, card text references cards, previous text, current text, author text, ip text, at timestamptz default clock_timestamp());
create table if not exists comments(
 seq bigserial primary key, card text references cards, author text, body text, at timestamptz default now());
create table if not exists access_list(ip text primary key, label text, expires timestamptz, seen timestamptz);
create table if not exists audit(
 seq bigserial primary key, ip text, role text, action text, result int, at timestamptz default now());
create index if not exists audit_ip on audit(ip,seq);
create table if not exists imports(
 seq bigserial primary key, at timestamptz default now(), members int, cards int, phones int, duplicates int, errors jsonb);
