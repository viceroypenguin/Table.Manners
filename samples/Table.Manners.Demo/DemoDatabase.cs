using Microsoft.Data.Sqlite;

namespace Table.Manners.Demo;

public static class DemoDatabase
{
	public static async Task InitializeAsync(string connectionString)
	{
		await using var connection = new SqliteConnection(connectionString);
		await connection.OpenAsync();

		await using var command = connection.CreateCommand();
		command.CommandText = "PRAGMA foreign_keys = ON;";
		await command.ExecuteNonQueryAsync();

		await using var transaction = connection.BeginTransaction(deferred: false);
		command.Transaction = transaction;
		command.CommandText = "PRAGMA user_version;";
		if (await command.ExecuteScalarAsync() is not 0L)
			return;

		command.CommandText = InitialDatabase;
		await command.ExecuteNonQueryAsync();
		await transaction.CommitAsync();
	}

	private const string InitialDatabase = """
		CREATE TABLE products (
			id INTEGER PRIMARY KEY,
			sku TEXT NOT NULL UNIQUE,
			name TEXT NOT NULL,
			category TEXT NOT NULL,
			unit_price_cents INTEGER NOT NULL CHECK (unit_price_cents >= 0),
			units_in_stock INTEGER NOT NULL DEFAULT 0 CHECK (units_in_stock >= 0),
			active BOOLEAN NOT NULL DEFAULT TRUE CHECK (active IN (0, 1)),
			description TEXT
		);

		CREATE TABLE customers (
			id INTEGER PRIMARY KEY,
			company TEXT NOT NULL,
			contact_name TEXT NOT NULL,
			email TEXT NOT NULL UNIQUE,
			city TEXT NOT NULL,
			region TEXT NOT NULL,
			joined_at TEXT NOT NULL
		);

		CREATE TABLE orders (
			id INTEGER PRIMARY KEY,
			order_number TEXT NOT NULL UNIQUE,
			customer_id INTEGER NOT NULL REFERENCES customers(id),
			status TEXT NOT NULL DEFAULT 'Pending'
				CHECK (status IN ('Pending', 'Processing', 'Shipped', 'Delivered', 'Cancelled')),
			ordered_at TEXT NOT NULL,
			shipped_at TEXT,
			notes TEXT
		);
		CREATE INDEX ix_orders_customer_id ON orders (customer_id);

		CREATE TABLE order_items (
			order_id INTEGER NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
			line_number INTEGER NOT NULL CHECK (line_number > 0),
			product_id INTEGER NOT NULL REFERENCES products(id),
			quantity INTEGER NOT NULL CHECK (quantity > 0),
			unit_price_cents INTEGER NOT NULL CHECK (unit_price_cents >= 0),
			PRIMARY KEY (order_id, line_number)
		);
		CREATE INDEX ix_order_items_product_id ON order_items (product_id);

		CREATE VIEW order_summary AS
		SELECT
			orders.id AS order_id,
			orders.order_number,
			customers.company AS customer,
			orders.status,
			orders.ordered_at,
			orders.shipped_at,
			COUNT(order_items.line_number) AS line_count,
			COALESCE(SUM(order_items.quantity * order_items.unit_price_cents), 0) AS total_cents
		FROM orders
		JOIN customers ON customers.id = orders.customer_id
		LEFT JOIN order_items ON order_items.order_id = orders.id
		GROUP BY orders.id;

		INSERT INTO products (sku, name, category, unit_price_cents, units_in_stock, active, description)
		VALUES
			('CK-101', 'Enamel Camp Mug', 'Camp Kitchen', 1450, 84, 1, 'Speckled enamel over steel, 350 mL.'),
			('CK-102', 'Ridge Kettle', 'Camp Kitchen', 3850, 19, 1, 'Stainless steel kettle with a folding handle.'),
			('CK-103', 'Trail Cutlery Set', 'Camp Kitchen', 1850, 62, 1, 'Three-piece stainless set in a canvas sleeve.'),
			('CK-104', 'Insulated Food Jar', 'Camp Kitchen', 2990, 45, 1, 'Leakproof double-wall jar, 650 mL.'),
			('CK-105', 'Cast Iron Skillet', 'Camp Kitchen', 4200, 13, 1, 'Preseasoned 25 cm skillet with a pour spout.'),
			('CK-106', 'Folding Camp Stove', 'Camp Kitchen', 6850, 7, 1, 'Compact two-burner stove with a windscreen.'),
			('CK-107', 'Bamboo Prep Board', 'Camp Kitchen', 1920, 28, 1, 'Reversible board with a juice groove.'),
			('CK-108', 'Stacking Steel Bowl', 'Camp Kitchen', 980, 0, 0, 'Brushed 500 mL bowl with a rolled rim.'),
			('FT-101', 'Field Repair Kit', 'Field Tools', 2850, 34, 1, 'Patches, spare buckles, and cord in a zip pouch.'),
			('FT-102', 'Folding Pruning Saw', 'Field Tools', 3480, 25, 1, 'Pull-cut blade with a rubberized handle.'),
			('FT-103', 'Multi-Bit Driver', 'Field Tools', 2490, 56, 1, 'Magnetic driver with six stored bits.'),
			('FT-104', 'Forged Camp Hatchet', 'Field Tools', 6400, 11, 1, 'Hickory handle with a leather edge guard.'),
			('FT-105', 'Compass Field Set', 'Field Tools', 2750, 38, 1, 'Baseplate compass with map scales and a lanyard.'),
			('FT-106', 'Cordage Roll', 'Field Tools', 1350, 73, 1, '15 m of braided utility line, slate blue.'),
			('FT-107', 'Measuring Tape', 'Field Tools', 1590, 81, 1, 'Five-metre tape with a locking thumb switch.'),
			('FT-108', 'Canvas Tool Roll', 'Field Tools', 3200, 8, 1, 'Waxed canvas roll with eight tool slots.'),
			('LT-101', 'Beacon Camp Lantern', 'Lighting', 4800, 33, 1, 'Rechargeable lantern with a warm LED diffuser.'),
			('LT-102', 'Summit Headlamp', 'Lighting', 3590, 51, 1, 'Dimmable beam with a red night mode.'),
			('LT-103', 'Magnetic Work Light', 'Lighting', 3190, 24, 1, 'Pivoting LED work light with a magnetic base.'),
			('LT-104', 'Pocket Flashlight', 'Lighting', 1900, 67, 1, 'Aluminium flashlight with a belt clip.'),
			('LT-105', 'Solar String Lights', 'Lighting', 3850, 12, 1, 'Eight weather-resistant lights on a 4 m string.'),
			('LT-106', 'Amber Tent Lamp', 'Lighting', 2250, 6, 1, 'Low-glare lamp with a hanging hook.'),
			('LT-107', 'Rechargeable Battery Pack', 'Lighting', 3150, 42, 1, 'Compact 5,000 mAh USB-C power bank.'),
			('LT-108', 'Lantern Diffuser', 'Lighting', 890, 31, 1, 'Frosted spare diffuser for the Beacon lantern.'),
			('PB-101', 'Ridgeline Daypack', 'Packs & Bags', 7800, 22, 1, '18 L daypack with a breathable back panel.'),
			('PB-102', 'Harbor Canvas Duffel', 'Packs & Bags', 8900, 9, 1, '45 L waxed canvas duffel with reinforced handles.'),
			('PB-103', 'Roll-Top Dry Bag', 'Packs & Bags', 2550, 40, 1, 'Welded 10 L bag with a roll-top closure.'),
			('PB-104', 'Trail Hip Pack', 'Packs & Bags', 3900, 30, 1, 'Two-litre utility pack with a padded belt.'),
			('PB-105', 'Everyday Gear Tote', 'Packs & Bags', 4400, 17, 1, 'Heavyweight canvas tote with interior dividers.'),
			('PB-106', 'Packing Cube Set', 'Packs & Bags', 2950, 37, 1, 'Three mesh-panel cubes in graduated sizes.'),
			('PB-107', 'Compass Sling', 'Packs & Bags', 4950, 15, 1, 'Five-litre sling with an adjustable strap.'),
			('PB-108', 'Ripstop Drawstring Bag', 'Packs & Bags', 1200, 0, 0, NULL),
			('SH-101', 'Meadow Two-Person Tent', 'Shelter', 21900, 7, 1, 'Freestanding mesh tent with a full rainfly.'),
			('SH-102', 'Field Tarp', 'Shelter', 5950, 16, 1, 'Reinforced 3 m square tarp with twelve tie points.'),
			('SH-103', 'Aluminium Tent Stakes', 'Shelter', 1750, 73, 1, 'Set of six Y-section stakes with pull loops.'),
			('SH-104', 'Closed-Cell Sleeping Mat', 'Shelter', 4600, 20, 1, 'Folding foam mat with a reflective surface.'),
			('SH-105', 'Wool Camp Blanket', 'Shelter', 6900, 12, 1, 'Charcoal wool-blend blanket with bound edges.'),
			('SH-106', 'Storm Guyline Set', 'Shelter', 1150, 48, 1, 'Four reflective lines with tension sliders.'),
			('SH-107', 'Tent Footprint', 'Shelter', 2990, 10, 1, 'Coated groundsheet sized for the Meadow tent.'),
			('SH-108', 'Compact Bivy Sack', 'Shelter', 9900, 6, 1, 'Emergency shelter with a vented hood.'),
			('SS-101', 'Trail First Aid Pouch', 'Site Safety', 2890, 29, 1, 'Compact kit for common minor field injuries.'),
			('SS-102', 'Safety Work Glasses', 'Site Safety', 1190, 90, 1, 'Wraparound clear lenses with soft nose pads.'),
			('SS-103', 'Reflective Marker Flags', 'Site Safety', 1480, 55, 1, 'Ten reusable high-visibility marker flags.'),
			('SS-104', 'Emergency Whistle', 'Site Safety', 690, 102, 1, 'Pealess safety whistle with a bright lanyard.'),
			('SS-105', 'Rain Cover', 'Site Safety', 2450, 34, 1, 'Reflective waterproof cover for a 25 L pack.'),
			('SS-106', 'Reusable Ear Plugs', 'Site Safety', 1050, 65, 1, 'Washable silicone plugs in a storage case.'),
			('SS-107', 'High-Visibility Vest', 'Site Safety', 1990, 44, 1, 'Adjustable mesh vest with reflective bands.'),
			('SS-108', 'Foil Emergency Blanket', 'Site Safety', 590, 118, 1, 'Pocket-size reflective blanket for field kits.'),
			('ST-101', 'Stacking Gear Crate', 'Storage', 4500, 38, 1, '32 L crate with side grips and stack guides.'),
			('ST-102', 'Weatherproof Case', 'Storage', 7950, 11, 1, 'Gasketed hard case with configurable foam.'),
			('ST-103', 'Field Notes Notebook', 'Storage', 1050, 97, 1, 'Weather-resistant pocket notebook.'),
			('ST-104', 'Cable Keeper Set', 'Storage', 850, 90, 1, 'Six reusable silicone cable ties.'),
			('ST-105', 'Canvas Gear Pouch', 'Storage', 1620, 59, 1, 'Flat zip pouch with a reinforced hanging loop.'),
			('ST-106', 'Parts Organizer', 'Storage', 2750, 27, 1, 'Clear-lid organizer with removable bins.'),
			('ST-107', 'Folding Utility Bin', 'Storage', 3600, 18, 1, '18 L collapsible bin with reinforced corners.'),
			('ST-108', 'Waterproof Document Sleeve', 'Storage', 1490, 0, 1, 'Transparent A5 sleeve with a welded seal.'),
			('WW-101', 'Waxed Utility Apron', 'Workwear', 5800, 21, 1, 'Cross-back apron with double-stitched pockets.'),
			('WW-102', 'Leather Work Gloves', 'Workwear', 2800, 46, 1, 'Unlined goatskin gloves with elastic wrists.'),
			('WW-103', 'Merino Watch Cap', 'Workwear', 2650, 26, 1, 'Ribbed merino-blend cap, forest green.'),
			('WW-104', 'Canvas Shop Jacket', 'Workwear', 11400, 8, 1, 'Unlined utility jacket with three patch pockets.'),
			('WW-105', 'Cushioned Trail Socks', 'Workwear', 1650, 58, 1, 'Merino-blend crew socks with a reinforced heel.'),
			('WW-106', 'Waterproof Field Shell', 'Workwear', 13500, 5, 1, 'Seam-sealed shell with a rollaway hood.'),
			('WW-107', 'Webbing Utility Belt', 'Workwear', 2400, 31, 1, 'Adjustable webbing with a low-profile buckle.'),
			('WW-108', 'Mesh Work Cap', 'Workwear', 2100, 0, 0, NULL);

		INSERT INTO customers (company, contact_name, email, city, region, joined_at)
		VALUES
			('Alder Peak Outfitters', 'Mara Chen', 'mara@alder-peak.example', 'Bend', 'OR', '2025-02-14'),
			('Hawthorn Field School', 'Nico Alvarez', 'nico@hawthorn-field.example', 'Eugene', 'OR', '2025-03-03'),
			('Riverbend Gear Exchange', 'Ellis Grant', 'ellis@riverbend-gear.example', 'Boise', 'ID', '2025-04-22'),
			('Juniper Works', 'Inez Patel', 'inez@juniper-works.example', 'Flagstaff', 'AZ', '2025-05-09'),
			('Cairn & Coast Supply', 'Amir Lawson', 'amir@cairn-coast.example', 'Santa Cruz', 'CA', '2025-06-08'),
			('Common Trail Cooperative', 'Tess Okafor', 'tess@common-trail.example', 'Missoula', 'MT', '2025-06-24'),
			('Hemlock Camp Company', 'Micah Brooks', 'micah@hemlock-camp.example', 'Duluth', 'MN', '2025-07-17'),
			('Larkspur Ridge Guides', 'Sofia Kim', 'sofia@larkspur-ridge.example', 'Durango', 'CO', '2025-08-18'),
			('Granite Avenue Workshop', 'Leo Ruiz', 'leo@granite-avenue.example', 'Reno', 'NV', '2025-09-05'),
			('Shoreline Field Station', 'Noor Price', 'noor@shoreline-field.example', 'Port Townsend', 'WA', '2025-10-11'),
			('Cobalt Camp Services', 'Samira Hall', 'samira@cobalt-camp.example', 'Bellingham', 'WA', '2026-01-16'),
			('Spruce Creek Mercantile', 'Jules Morgan', 'jules@spruce-creek.example', 'Asheville', 'NC', '2026-02-05'),
			('Pineglass Trail Society', 'Devon Singh', 'devon@pineglass-trail.example', 'Burlington', 'VT', '2026-03-19'),
			('Westwind Training Center', 'Ada Jensen', 'ada@westwind-training.example', 'Spokane', 'WA', '2026-04-07'),
			('Copper Finch Goods', 'Rowan Miles', 'rowan@copper-finch.example', 'Santa Fe', 'NM', '2026-04-30'),
			('Daybreak Lodge', 'Liv Martin', 'liv@daybreak-lodge.example', 'Hood River', 'OR', '2026-06-11');

		WITH RECURSIVE order_seed(number) AS (
			SELECT 1
			UNION ALL
			SELECT number + 1 FROM order_seed WHERE number < 32
		)
		INSERT INTO orders (order_number, customer_id, status, ordered_at, shipped_at, notes)
		SELECT
			printf('NS-%04d', 1000 + number),
			1 + (number * 7 % 16),
			CASE
				WHEN number IN (8, 19) THEN 'Cancelled'
				WHEN number >= 30 THEN 'Pending'
				WHEN number >= 28 THEN 'Processing'
				WHEN number >= 24 THEN 'Shipped'
				ELSE 'Delivered'
			END,
			datetime('2026-08-17 09:00:00', printf('+%d days', number)),
			CASE WHEN number < 28 AND number NOT IN (8, 19)
				THEN datetime('2026-08-17 14:00:00', printf('+%d days', number + 1))
			END,
			CASE number % 7
				WHEN 1 THEN 'Deliver to receiving dock.'
				WHEN 3 THEN 'Email the packing list to the buyer.'
				WHEN 6 THEN 'Hold for warehouse pickup.'
			END
		FROM order_seed;

		WITH line_number(number) AS (VALUES (1), (2), (3), (4))
		INSERT INTO order_items (order_id, line_number, product_id, quantity, unit_price_cents)
		SELECT
			orders.id,
			line_number.number,
			products.id,
			1 + (orders.id + line_number.number * 2) % 7,
			products.unit_price_cents
		FROM orders
		CROSS JOIN line_number
		JOIN products ON products.id = 1 + (orders.id * 13 + line_number.number * 7) % 64
		WHERE line_number.number <= 2 + orders.id % 3;

		PRAGMA user_version = 1;
		""";
}
