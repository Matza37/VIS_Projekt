-- IS Dřevovýroba – databázové schéma (PostgreSQL 16)
-- Vytváří ho aplikace při prvním spuštění (nebo menu Diagnostika → Obnovit demo data).
-- Časy jsou uloženy jako lokální čas (timestamp bez časové zóny).

CREATE TABLE user_accounts (
  id            serial PRIMARY KEY,
  login         varchar(100) UNIQUE,
  password_hash char(64),
  password_salt char(32),
  role          varchar(20) NOT NULL,
  created_at    timestamp NOT NULL,
  updated_at    timestamp NOT NULL
);

-- Class Table Inheritance: customers / employees sdílejí id s user_accounts
CREATE TABLE customers (
  id         int PRIMARY KEY REFERENCES user_accounts(id),
  first_name varchar(50) NOT NULL,
  last_name  varchar(50) NOT NULL,
  email      varchar(100) NOT NULL UNIQUE,
  phone      varchar(20),
  street     varchar(100),
  city       varchar(60),
  zip        char(5)
);

CREATE TABLE employees (
  id         int PRIMARY KEY REFERENCES user_accounts(id),
  first_name varchar(50) NOT NULL,
  last_name  varchar(50) NOT NULL,
  phone      varchar(20),
  active     boolean NOT NULL DEFAULT true
);

CREATE TABLE suppliers (
  id             serial PRIMARY KEY,
  name           varchar(100) NOT NULL,
  street         varchar(100),
  city           varchar(60),
  zip            char(5),
  phone          varchar(20),
  distance_km    numeric(6,1) NOT NULL,
  lead_time_days int NOT NULL,
  created_at     timestamp NOT NULL,
  updated_at     timestamp NOT NULL
);

CREATE TABLE raw_materials (
  id                  serial PRIMARY KEY,
  name                varchar(50) NOT NULL UNIQUE,
  stock_kg            numeric(10,1) NOT NULL CHECK (stock_kg >= 0),
  reserved_kg         numeric(10,1) NOT NULL CHECK (reserved_kg >= 0),
  min_stock_kg        numeric(10,1) NOT NULL,
  default_supplier_id int REFERENCES suppliers(id),
  created_at          timestamp NOT NULL,
  updated_at          timestamp NOT NULL
);

CREATE TABLE products (
  id             serial PRIMARY KEY,
  name           varchar(100) NOT NULL,
  type           varchar(20) NOT NULL,
  description    text,
  sale_unit      varchar(30) NOT NULL,
  unit_weight_kg numeric(8,2) NOT NULL,
  price          numeric(10,2) NOT NULL CHECK (price >= 0),
  stock_kg       numeric(10,1) NOT NULL CHECK (stock_kg >= 0),
  reserved_kg    numeric(10,1) NOT NULL CHECK (reserved_kg >= 0),
  min_stock_kg   numeric(10,1) NOT NULL,
  active         boolean NOT NULL DEFAULT true,
  created_at     timestamp NOT NULL,
  updated_at     timestamp NOT NULL
);

-- Association Table Mapping: receptura (M:N výrobek – surovina)
CREATE TABLE product_materials (
  product_id      int REFERENCES products(id),
  raw_material_id int REFERENCES raw_materials(id),
  share_percent   numeric(5,2) NOT NULL,
  PRIMARY KEY (product_id, raw_material_id)
);

CREATE TABLE orders (
  id                     serial PRIMARY KEY,
  number                 varchar(20) UNIQUE NOT NULL,
  customer_id            int NOT NULL REFERENCES customers(id),
  status                 varchar(20) NOT NULL,
  distance_km            numeric(6,1),
  estimated_delivery     date,
  delivery_street        varchar(100),
  delivery_city          varchar(60),
  delivery_zip           char(5),
  contact_phone          varchar(20),
  note                   varchar(500),
  goods_price            numeric(10,2),
  shipping_price         numeric(10,2),
  discount               numeric(10,2),
  total_price            numeric(10,2),
  at_risk                boolean NOT NULL DEFAULT false,
  created_by_employee_id int REFERENCES employees(id),
  created_at             timestamp NOT NULL,
  updated_at             timestamp NOT NULL
);

-- Dependent Mapping; log_* = Embedded Value LogDimensions; delivery_configuration = Serialized LOB
CREATE TABLE order_items (
  id                     serial PRIMARY KEY,
  order_id               int NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
  product_id             int NOT NULL REFERENCES products(id),
  quantity               int NOT NULL CHECK (quantity > 0),
  unit_price             numeric(10,2) NOT NULL,
  log_length_cm          int,
  log_max_split_width_cm int,
  delivery_configuration jsonb
);

CREATE TABLE machines (
  id                   serial PRIMARY KEY,
  name                 varchar(60) NOT NULL,
  production_type      varchar(20) NOT NULL,
  capacity_kg_per_hour numeric(8,1) NOT NULL,
  status               varchar(20) NOT NULL,
  created_at           timestamp NOT NULL,
  updated_at           timestamp NOT NULL
);

CREATE TABLE production_tasks (
  id            serial PRIMARY KEY,
  number        varchar(20) UNIQUE NOT NULL,
  product_id    int NOT NULL REFERENCES products(id),
  order_id      int REFERENCES orders(id),
  planned_kg    numeric(10,1) NOT NULL CHECK (planned_kg > 0),
  actual_kg     numeric(10,1),
  priority      varchar(10) NOT NULL,
  status        varchar(20) NOT NULL,
  machine_id    int REFERENCES machines(id),
  operator_id   int REFERENCES employees(id),
  started_at    timestamp,
  estimated_end timestamp,
  finished_at   timestamp,
  created_at    timestamp NOT NULL,
  updated_at    timestamp NOT NULL
);

CREATE TABLE fault_logs (
  id                 serial PRIMARY KEY,
  machine_id         int NOT NULL REFERENCES machines(id),
  production_task_id int REFERENCES production_tasks(id),
  fault_type         varchar(20) NOT NULL,
  delay_minutes      int,
  description        varchar(500),
  reported_by        int REFERENCES employees(id),
  created_at         timestamp NOT NULL
);

CREATE TABLE supply_requests (
  id          serial PRIMARY KEY,
  supplier_id int NOT NULL REFERENCES suppliers(id),
  status      varchar(20) NOT NULL,
  created_at  timestamp NOT NULL,
  updated_at  timestamp NOT NULL
);

CREATE TABLE supply_request_items (
  id                serial PRIMARY KEY,
  supply_request_id int NOT NULL REFERENCES supply_requests(id) ON DELETE CASCADE,
  raw_material_id   int NOT NULL REFERENCES raw_materials(id),
  quantity_kg       numeric(10,1) NOT NULL CHECK (quantity_kg > 0)
);

CREATE TABLE daily_routes (
  id         serial PRIMARY KEY,
  route_date date NOT NULL,
  driver_id  int NOT NULL REFERENCES employees(id),
  status     varchar(20) NOT NULL,
  created_at timestamp NOT NULL,
  updated_at timestamp NOT NULL,
  UNIQUE (route_date, driver_id)
);

-- Single Table Inheritance: task_type 'D' = DeliveryTask, 'P' = PickupTask
CREATE TABLE route_tasks (
  id                serial PRIMARY KEY,
  daily_route_id    int REFERENCES daily_routes(id) ON DELETE CASCADE,
  task_type         char(1) NOT NULL CHECK (task_type IN ('D','P')),
  sequence          int NOT NULL,
  planned_time      timestamp,
  distance_km       numeric(6,1),
  status            varchar(20) NOT NULL,
  order_id          int REFERENCES orders(id),
  supply_request_id int REFERENCES supply_requests(id),
  postponed_to      date,
  created_at        timestamp NOT NULL,
  updated_at        timestamp NOT NULL
);

CREATE TABLE pickup_task_lines (
  id              serial PRIMARY KEY,
  route_task_id   int NOT NULL REFERENCES route_tasks(id) ON DELETE CASCADE,
  raw_material_id int NOT NULL REFERENCES raw_materials(id),
  ordered_kg      numeric(10,1) NOT NULL,
  loaded_kg       numeric(10,1)
);

CREATE TABLE notifications (
  id           serial PRIMARY KEY,
  recipient_id int REFERENCES employees(id),
  severity     varchar(10) NOT NULL,
  text         varchar(500) NOT NULL,
  is_read      boolean NOT NULL DEFAULT false,
  created_at   timestamp NOT NULL
);

CREATE TABLE communication_logs (
  id          serial PRIMARY KEY,
  customer_id int NOT NULL REFERENCES customers(id),
  order_id    int REFERENCES orders(id),
  channel     varchar(10) NOT NULL,
  text        varchar(500) NOT NULL,
  sent_at     timestamp NOT NULL
);

CREATE TABLE audit_logs (
  id         serial PRIMARY KEY,
  user_id    int REFERENCES user_accounts(id),
  action     varchar(50) NOT NULL,
  entity     varchar(50) NOT NULL,
  entity_id  int,
  old_value  varchar(500),
  new_value  varchar(500),
  timestamp  timestamp NOT NULL
);

CREATE TABLE sequences (
  name       varchar(30) NOT NULL,
  year       int NOT NULL,
  last_value int NOT NULL,
  PRIMARY KEY (name, year)
);

CREATE INDEX ix_orders_customer ON orders(customer_id);
CREATE INDEX ix_orders_status ON orders(status);
CREATE INDEX ix_production_tasks_status ON production_tasks(status);
CREATE INDEX ix_route_tasks_route ON route_tasks(daily_route_id);
CREATE INDEX ix_audit_logs_entity ON audit_logs(entity, timestamp);
