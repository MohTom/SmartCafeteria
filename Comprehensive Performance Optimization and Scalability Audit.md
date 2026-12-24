# Task: Comprehensive Performance Optimization and Scalability Audit

## Project context

You are working as a senior .NET software engineer, database performance specialist, WPF architect, and QA automation engineer.

The existing application uses:

- .NET / C#
- WPF
- MVVM architecture
- SQLite database

The application works well with a small database but becomes progressively slower as the number of products, orders, and order items increases.

Your objective is to identify and eliminate performance bottlenecks without breaking any existing functionality, business logic, UI design, or database integrity.

Do not immediately start modifying code. First understand the entire solution, investigate the root causes, establish performance baselines, and create a comprehensive implementation plan.

# Phase 0 — Discover and use relevant skills

Before beginning implementation, use the available **find skills** capability to discover the most relevant skills for this project.

Search for skills related to:

- .NET and C# performance optimization
- WPF performance and UI virtualization
- MVVM architecture
- SQLite query optimization
- SQL indexing and query execution plans
- Entity Framework Core optimization, if applicable
- N+1 query detection
- Memory profiling and memory leak detection
- Async programming and concurrency
- Automated unit testing
- Integration testing
- WPF UI testing
- Performance benchmarking
- Regression testing
- Database migration safety

Evaluate the discovered skills based on their relevance, quality, compatibility, and maintenance status.

Install or use the most appropriate available skills where permitted. Avoid unnecessary dependencies and do not install untrusted skills.

If a suitable skill is unavailable, continue using your existing engineering capabilities.

Document the selected skills and how they will be used.

# Phase 1 — Understand the existing application

Inspect the entire solution, including:

- Projects and dependencies
- Views and XAML files
- ViewModels
- Models and entities
- Repositories
- Services
- Database access layer
- SQLite schema
- Database migrations
- Dependency injection configuration
- Navigation system
- Product management
- Order management
- Inventory management
- Reports and dashboards
- Invoice generation and printing
- Existing automated tests

Identify the actual database access technology being used, such as:

- Entity Framework Core
- Dapper
- Microsoft.Data.Sqlite
- System.Data.SQLite
- Raw SQL
- Custom repositories

Adapt all optimizations to the actual implementation. Do not introduce Entity Framework or another ORM simply for optimization purposes.

Create a file named:

`PERFORMANCE_AUDIT.md`

This file must serve as the central progress tracker throughout the entire task.

Include:

- Application architecture
- Database architecture
- Identified bottlenecks
- Evidence supporting each finding
- Affected files and methods
- Root causes
- Proposed solutions
- Implementation priorities
- Testing requirements
- Baseline measurements
- Post-optimization measurements
- Completed and pending tasks

# Phase 2 — Establish performance baselines

Before changing production code, measure the current application's performance.

Create realistic, isolated test databases using the application's actual database schema and relationships.

Test multiple dataset sizes:

| Dataset | Products | Orders | Order items |
|---|---:|---:|---:|
| Small | 1,000 | 5,000 | 20,000 |
| Medium | 10,000 | 50,000 | 200,000 |
| Large | 50,000 | 250,000 | 1,000,000 |
| Stress | 100,000 | 1,000,000 | 5,000,000 |

Run larger datasets when hardware resources permit.

Never use or modify the production database for testing.

Measure:

- Application startup time
- Product page loading time
- Product search latency
- Barcode lookup latency
- Category filtering time
- Order history loading time
- Order details loading time
- Adding products to an order
- Order saving time
- Inventory update time
- Dashboard loading time
- Report generation time
- Invoice generation time
- Navigation responsiveness
- CPU utilization
- Memory consumption
- SQL query count
- SQL execution time
- UI rendering time
- UI thread blocking

Use appropriate profiling and benchmarking tools available in the environment.

Run repeated measurements and record median and, where practical, 95th percentile latency.

Record cold-start and warm-cache results separately.

# Phase 3 — Database and SQL optimization

## 3.1 Detect and eliminate N+1 queries

Inspect all database access methods for:

- Database queries inside loops
- Repository calls inside loops
- Lazy-loading navigation properties
- Repeated queries for related entities
- Repeated product lookups
- Repeated order item lookups
- Queries triggered by property getters
- Queries triggered by WPF bindings

Replace inefficient patterns with appropriate:

- SQL joins
- Batch queries
- DTO projections
- Eager loading
- Grouped queries
- Dictionary-based lookups
- Explicit loading

Avoid replacing N+1 queries with unnecessarily large Cartesian-product queries.

Verify the number of executed SQL commands before and after optimization.

## 3.2 Optimize database indexes

Inspect the existing SQLite schema and identify missing or redundant indexes.

Pay particular attention to:

- Product barcode
- Product name
- Product category ID
- Order date
- Order status
- Customer ID
- Order number
- Order item order ID
- Order item product ID
- Frequently joined columns
- Frequently filtered columns

Use `EXPLAIN QUERY PLAN` to verify actual query execution plans.

Create appropriate composite indexes for frequently combined filters and sorting operations.

Do not blindly index every column.

Implement index changes through safe, versioned database migrations.

## 3.3 Eliminate unbounded queries

Find all queries that load entire tables into memory.

Replace unnecessary full-table loading with:

- Database-side filtering
- Database-side sorting
- Pagination
- Keyset pagination where appropriate
- Selective projections
- Aggregation queries

Ensure filtering and pagination occur before materialization.

Use stable, deterministic ordering for paginated results.

Do not silently truncate data required by business operations or reports.

## 3.4 Optimize data retrieval

Avoid unnecessary `SELECT *` queries.

Retrieve only the columns required by each operation.

Avoid loading:

- Product images
- Large descriptions
- Binary data
- Full navigation properties
- Entire order histories

when they are not needed.

Use lightweight DTOs for read-only screens.

If EF Core is used, review:

- AsNoTracking()
- Projection with Select()
- DbContext lifetime
- Change tracker growth
- Include() usage
- Split queries where appropriate
- Lazy-loading configuration

## 3.5 Optimize database writes

Review:

- Individual inserts inside loops
- Repeated SaveChanges calls
- Excessive transaction commits
- Repeated connection creation patterns
- Long-running transactions
- Unnecessary updates
- Inventory update operations

Implement appropriate batching and transactions.

Ensure order creation, order items, inventory changes, and financial records remain atomic and consistent.

Preserve existing concurrency behavior and prevent duplicate orders.

## 3.6 Review SQLite configuration

Evaluate:

- WAL journal mode
- Synchronous settings
- Busy timeout
- Foreign key enforcement
- Connection lifetime
- Transaction duration
- Database locking
- WAL checkpoint behavior
- Database maintenance

Do not reduce transaction durability without documenting the trade-offs.

Prioritize data integrity, especially for financial transactions.

Do not execute VACUUM on every application startup.

# Phase 4 — WPF UI optimization

## 4.1 Enable and verify UI virtualization

Inspect all large collection-based controls:

- DataGrid
- ListView
- ListBox
- TreeView
- ItemsControl
- Custom product grids

Enable virtualization and container recycling where supported.

Identify layouts that disable virtualization, including:

- External ScrollViewer containers
- Unconstrained StackPanels
- Non-virtualizing WrapPanels
- Inefficient custom item panels

Verify that virtualization actually works at runtime.

Do not change the visual design unnecessarily.

## 4.2 Optimize XAML rendering

Review:

- Complex DataTemplates
- ControlTemplates
- Deeply nested visual trees
- Excessive Grid nesting
- DropShadowEffect
- Blur effects
- Continuous animations
- Transparent layers
- Image loading
- Value converters
- Triggers
- Layout recalculations
- Unnecessary bindings

Simplify expensive visual structures while preserving the current appearance and functionality.

## 4.3 Optimize ObservableCollection usage

Identify:

- Thousands of individual collection notifications
- Repeated collection clearing and rebuilding
- Unnecessary full-page refreshes
- Repeated CollectionView refreshes

Implement appropriate collection replacement, batching, or incremental updates.

Preserve selection, sorting, filtering, and scroll position where applicable.

## 4.4 Prevent UI thread blocking

Find and eliminate unnecessary blocking operations involving:

- Task.Result
- Task.Wait()
- GetAwaiter().GetResult()
- Long-running synchronous database operations
- Heavy calculations
- Report generation
- File processing
- Image processing

Use appropriate asynchronous patterns.

Remember that Microsoft.Data.Sqlite asynchronous methods may execute synchronously internally.

Where necessary, move expensive database work to background execution with properly scoped connections or contexts.

Do not share database connections or DbContext instances concurrently across threads.

Ensure all UI-bound changes occur safely on the WPF dispatcher.

## 4.5 Optimize product search

Implement:

- Search debouncing, approximately 250–400 ms
- Cancellation or supersession of outdated requests
- Protection against stale search results
- Indexed barcode lookups
- Efficient search filtering
- Pagination where appropriate

Preserve immediate barcode scanner behavior.

Do not introduce unnecessary delays into barcode-based order entry.

# Phase 5 — MVVM and application architecture optimization

Inspect all ViewModels and services for:

- Expensive property getters
- Database access inside getters
- Excessive PropertyChanged notifications
- Repeated calculations
- Repeated LINQ enumeration
- Nested loops
- Repeated FirstOrDefault searches
- Repeated collection sorting
- Unnecessary object allocations
- Duplicate service calls
- Excessive dependency injection lifetimes
- Unnecessary page initialization
- Eager loading of unused modules

Replace inefficient lookup patterns with:

- Dictionary<TKey, TValue>
- HashSet<T>
- Lookup<TKey, TValue>
- Precomputed values
- Appropriate caching

Implement lazy initialization of expensive modules where appropriate.

Avoid unnecessary architectural rewrites.

# Phase 6 — Memory management and resource disposal

Investigate:

- Memory leaks
- Event handlers not unsubscribed
- Messenger subscriptions
- Static collections
- Singleton services retaining ViewModels
- DispatcherTimers
- Navigation history retaining old pages
- Undisposed database connections
- Undisposed DbContext instances
- Undisposed streams
- Image resources
- Background tasks continuing after navigation
- CancellationTokenSource disposal
- Unbounded caches

Perform repeated navigation tests.

Compare memory snapshots before and after repeated operations.

Ensure memory usage stabilizes during extended application usage.

# Phase 7 — Reports, dashboards and caching

Optimize:

- Daily sales reports
- Monthly sales reports
- Profit calculations
- Inventory reports
- Product statistics
- Order summaries
- Dashboard statistics

Perform aggregation inside SQLite whenever appropriate.

Avoid loading entire order histories into memory to calculate totals.

Evaluate summary tables or incremental aggregates only when justified by measurements.

Implement bounded caching for frequently accessed, rarely changing data.

Potential cache candidates:

- Categories
- Units
- Application settings
- Product lookup metadata
- Reference data

Implement proper cache invalidation.

Never rely on stale cached data for:

- Stock availability
- Financial balances
- Transaction totals
- Current product prices during order processing

Preserve historical order prices and financial records.

# Phase 8 — Automated testing

Create or expand the existing test projects.

Use the existing testing framework where possible. Introduce additional testing dependencies only when justified.

## 8.1 Unit tests

Create tests for:

- Product search
- Product filtering
- Product lookup
- Order calculations
- Discounts
- Taxes
- Inventory calculations
- Order totals
- Profit calculations
- Pagination
- Cache invalidation
- ViewModel behavior
- Search debouncing
- Cancellation behavior
- Error handling

Verify both normal and edge cases.

## 8.2 Database integration tests

Use isolated temporary SQLite databases.

Test:

- Product creation
- Product modification
- Product deletion
- Order creation
- Order modification
- Order cancellation
- Order item relationships
- Inventory updates
- Transaction rollback
- Foreign key integrity
- Database migrations
- Pagination correctness
- Sorting correctness
- Filtering correctness
- Concurrent operations where applicable
- Duplicate order prevention
- Financial consistency

Verify that optimized queries return the same correct results as the original implementation.

## 8.3 Query performance tests

Create automated tests or benchmarks that detect:

- N+1 queries
- Excessive SQL command counts
- Unbounded result sets
- Repeated database queries
- Missing required indexes
- Query performance regressions

For critical operations, establish reasonable query-count budgets based on the actual implementation.

For example, loading a page of orders must not execute one additional SQL query per order.

## 8.4 WPF and UI regression tests

Where the environment supports Windows UI automation, create automated tests for:

- Application startup
- Navigation
- Product management
- Product search
- Adding products to an order
- Barcode entry
- Quantity modification
- Order saving
- Order history
- Report generation
- Invoice preview
- Printing workflow
- Keyboard navigation

Verify that existing UI functionality and visual behavior remain intact.

If UI automation cannot run in the current environment, document the limitation and provide an executable Windows test procedure.

Do not claim that unexecuted tests passed.

## 8.5 Performance benchmarks

Create a dedicated performance benchmark suite.

Measure before and after optimization:

- Product loading
- Product search
- Barcode lookup
- Order history
- Order details
- Order saving
- Inventory updates
- Dashboard queries
- Report generation
- Memory consumption

Use realistic database sizes.

Ensure benchmarks are repeatable and use isolated test data.

Record results in:

`PERFORMANCE_BENCHMARKS.md`

## 8.6 Regression testing

Run the complete existing test suite before and after each major optimization.

Add regression tests for every confirmed performance-related bug.

Do not delete, weaken, or disable existing tests merely to make the build pass.

# Phase 9 — Incremental implementation

Do not implement all changes simultaneously.

Follow this sequence:

1. Establish baseline and existing test results.
2. Fix critical database query bottlenecks.
3. Optimize indexes and pagination.
4. Optimize WPF virtualization and rendering.
5. Resolve UI thread blocking.
6. Optimize MVVM collection updates.
7. Fix memory leaks and resource management.
8. Optimize reports and dashboards.
9. Implement justified caching.
10. Run full regression and scalability tests.

For every task:

- Identify the root cause.
- Document the proposed fix.
- Add or update relevant tests.
- Implement the smallest appropriate change.
- Build the solution.
- Run relevant automated tests.
- Measure performance.
- Verify existing functionality.
- Update PERFORMANCE_AUDIT.md.
- Mark the task complete only after successful verification.

If a change introduces a regression, investigate and correct it before continuing.

# Phase 10 — Safety and development rules

Mandatory rules:

- Do not rewrite the entire application.
- Do not remove existing features.
- Do not change business rules without explicit approval.
- Do not modify production data.
- Do not delete existing database records.
- Do not introduce breaking schema changes.
- Do not introduce unnecessary third-party libraries.
- Preserve the existing MVVM architecture.
- Preserve the existing WPF visual design.
- Preserve Arabic and RTL support if present.
- Preserve invoice layouts and printing functionality.
- Preserve financial calculations and historical records.
- Preserve inventory accuracy.
- Avoid premature optimization.
- Optimize based on measured evidence.
- Keep changes small and reviewable.
- Use safe, versioned database migrations.
- Do not hide exceptions or suppress failing tests.
- Do not report successful tests that were not actually executed.
- Maintain backward compatibility wherever possible.

# Phase 11 — Performance acceptance criteria

Use the following as initial performance targets, subject to baseline measurements and hardware limitations:

| Operation | Target |
|---|---:|
| Indexed barcode lookup | Under 50 ms |
| Product search query | Under 150 ms |
| Product page loading | Under 500 ms |
| Order history page loading | Under 500 ms |
| Order details loading | Under 300 ms |
| UI interaction | No noticeable freezing |
| Search query count | No N+1 behavior |
| Memory usage | Stable during extended usage |

These are optimization targets, not permission to compromise correctness.

Measure database execution separately from UI rendering.

If a target cannot be achieved, document the reason and remaining bottleneck.

# Phase 12 — Final production-readiness review

After completing the optimizations, perform an independent final review as a senior QA engineer.

Verify:

- All projects build successfully.
- All existing tests pass.
- All new tests pass.
- Database migrations work correctly.
- Existing data remains compatible.
- Financial calculations remain correct.
- Inventory quantities remain correct.
- No duplicate orders are introduced.
- No N+1 query problems remain in critical workflows.
- Large datasets do not freeze the UI.
- Memory usage remains stable.
- Search results remain correct.
- Reports remain accurate.
- Invoice printing remains functional.
- No existing features have been removed.
- No unnecessary dependencies have been introduced.

Run the application against realistic large test databases.

Compare all critical performance metrics against the original baseline.

# Required deliverables

1. Optimized application source code.
2. PERFORMANCE_AUDIT.md
3. PERFORMANCE_BENCHMARKS.md
4. Automated unit tests.
5. Automated integration tests.
6. Performance regression tests.
7. UI regression tests where supported.
8. Isolated test database generators.
9. Safe database migrations.
10. Final performance and production-readiness report.

The final report must include:

- Root causes discovered.
- Fixes implemented.
- Files modified.
- Skills discovered and used.
- Tests created.
- Tests executed.
- Test results.
- Before-and-after performance measurements.
- Remaining risks.
- Unresolved issues.
- Recommended future improvements.

# Execution instructions

Begin with Phase 0 and Phase 1.

Discover relevant skills, inspect the existing solution, and establish the baseline before implementing optimizations.

Maintain PERFORMANCE_AUDIT.md after every completed task so that another agent can continue the work if the current session ends.

Proceed through the phases systematically.

Do not stop after producing an analysis or plan. Implement the verified fixes, create the corresponding tests, execute the tests, and validate the results.

The primary objective is a faster, more scalable, responsive, and reliable application without sacrificing existing functionality or data integrity.