//! A map keyed by metadata row number.
//!
//! Rows are small dense integers starting at 1, so a vector indexed by row is
//! both smaller than a hash map and constant-time to read. That matters
//! because the interpreter resolves a token on every call, field access and
//! type test: with `std` those lookups hashed with SipHash, and without it
//! `HashMap` is a `BTreeMap`, so each was a tree walk.

#[allow(unused_imports)]
use crate::prelude::*;

#[derive(Debug, Clone)]
pub struct RowMap<T> {
    slots: Vec<Option<T>>,
    len: usize,
}

impl<T> Default for RowMap<T> {
    fn default() -> Self {
        Self::new()
    }
}

impl<T> RowMap<T> {
    pub const fn new() -> Self {
        Self { slots: Vec::new(), len: 0 }
    }

    #[inline]
    pub fn get(&self, row: &u32) -> Option<&T> {
        self.slots.get(*row as usize).and_then(Option::as_ref)
    }

    #[inline]
    pub fn get_mut(&mut self, row: &u32) -> Option<&mut T> {
        self.slots.get_mut(*row as usize).and_then(Option::as_mut)
    }

    #[inline]
    pub fn contains_key(&self, row: &u32) -> bool {
        self.get(row).is_some()
    }

    pub fn insert(&mut self, row: u32, value: T) -> Option<T> {
        let i = row as usize;
        if i >= self.slots.len() {
            self.slots.resize_with(i + 1, || None);
        }
        let old = self.slots[i].replace(value);
        if old.is_none() {
            self.len += 1;
        }
        old
    }

    pub fn remove(&mut self, row: &u32) -> Option<T> {
        let old = self.slots.get_mut(*row as usize).and_then(Option::take);
        if old.is_some() {
            self.len -= 1;
        }
        old
    }

    pub fn len(&self) -> usize {
        self.len
    }

    pub fn is_empty(&self) -> bool {
        self.len == 0
    }

    pub fn values(&self) -> impl Iterator<Item = &T> {
        self.slots.iter().filter_map(Option::as_ref)
    }

    /// Rows and values in row order.
    pub fn iter(&self) -> impl Iterator<Item = (u32, &T)> {
        self.slots.iter().enumerate().filter_map(|(i, v)| v.as_ref().map(|v| (i as u32, v)))
    }

    pub fn keys(&self) -> impl Iterator<Item = u32> + '_ {
        self.iter().map(|(k, _)| k)
    }
}

impl<T> core::ops::Index<&u32> for RowMap<T> {
    type Output = T;

    fn index(&self, row: &u32) -> &T {
        self.get(row).expect("no entry for row")
    }
}

/// Entries in one page of a [`Sparse`]: a class's methods are neighbours.
const PAGE: usize = 32;

/// What one thread remembers of some of the program's methods, types or
/// fields, by their number.
///
/// A program with a web server or a database has 70,000 methods and a thread
/// of it runs a few hundred. As a flat vector each such table was as long as
/// the highest number met -- about a megabyte, in every thread, seven times
/// over -- so this one has only the pages something was put in.
#[derive(Debug, Clone)]
pub struct Sparse<T> {
    pages: Vec<Option<Box<[Option<T>; PAGE]>>>,
}

impl<T> Default for Sparse<T> {
    fn default() -> Self {
        Self::new()
    }
}

impl<T> Sparse<T> {
    pub const fn new() -> Self {
        Self { pages: Vec::new() }
    }

    #[inline]
    pub fn get(&self, i: usize) -> Option<&T> {
        self.pages.get(i / PAGE)?.as_ref()?[i % PAGE].as_ref()
    }

    fn slot(&mut self, i: usize) -> &mut Option<T> {
        if i / PAGE >= self.pages.len() {
            self.pages.resize_with(i / PAGE + 1, || None);
        }
        let page = self.pages[i / PAGE].get_or_insert_with(|| Box::new([const { None }; PAGE]));
        &mut page[i % PAGE]
    }

    pub fn insert(&mut self, i: usize, value: T) {
        *self.slot(i) = Some(value);
    }

    /// The entry at `i`, which `make` gives if there is none.
    pub fn entry(&mut self, i: usize, make: impl FnOnce() -> T) -> &mut T {
        self.slot(i).get_or_insert_with(make)
    }

    pub fn values(&self) -> impl Iterator<Item = &T> {
        self.pages.iter().flatten().flat_map(|page| page.iter().flatten())
    }

    pub fn clear(&mut self) {
        self.pages.clear();
    }
}

/// Entries in one page of [`Entries`].
const SHARED: usize = 64;

/// The types, methods or fields of a program, which every thread has its own
/// list of: pages and entries belong to all of them until one changes
/// something, and then to that one alone.
///
/// Copying a flat list of pointers for a new thread meant counting up in every
/// entry, all over memory -- 100,000 of them took longer than everything else a
/// thread needs to start.
#[derive(Debug)]
pub struct Entries<T> {
    pages: Vec<Arc<[Option<Arc<T>>; SHARED]>>,
    len: usize,
}

impl<T> Default for Entries<T> {
    fn default() -> Self {
        Self { pages: Vec::new(), len: 0 }
    }
}

impl<T> Clone for Entries<T> {
    fn clone(&self) -> Self {
        Self { pages: self.pages.clone(), len: self.len }
    }
}

impl<T> Entries<T> {
    pub fn len(&self) -> usize {
        self.len
    }

    pub fn push(&mut self, value: T) {
        if self.len % SHARED == 0 {
            self.pages.push(Arc::new([const { None }; SHARED]));
        }
        let page = Arc::make_mut(&mut self.pages[self.len / SHARED]);
        page[self.len % SHARED] = Some(Arc::new(value));
        self.len += 1;
    }

    /// Another handle on the entry at `i`.
    pub fn share(&self, i: usize) -> Arc<T> {
        self.at(i).clone()
    }

    /// Puts another entry in the place of the one at `i`.
    pub fn replace(&mut self, i: usize, value: T) {
        Arc::make_mut(&mut self.pages[i / SHARED])[i % SHARED] = Some(Arc::new(value));
    }

    pub fn iter(&self) -> impl Iterator<Item = &T> {
        self.pages.iter().flat_map(|page| page.iter().flatten()).map(|entry| &**entry)
    }

    #[inline]
    fn at(&self, i: usize) -> &Arc<T> {
        match &self.pages[i / SHARED][i % SHARED] {
            Some(entry) => entry,
            None => absent(i),
        }
    }
}

impl<T: Clone> Entries<T> {
    /// The entry at `i`, to change it for this list.
    pub fn change(&mut self, i: usize) -> &mut T {
        match &mut Arc::make_mut(&mut self.pages[i / SHARED])[i % SHARED] {
            Some(entry) => Arc::make_mut(entry),
            None => absent(i),
        }
    }
}

impl<T> core::ops::Index<usize> for Entries<T> {
    type Output = T;

    #[inline]
    fn index(&self, i: usize) -> &T {
        self.at(i)
    }
}

#[cold]
#[inline(never)]
fn absent(i: usize) -> ! {
    panic!("no entry {i} in the registry")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_sparse_table_has_the_pages_it_needs() {
        let mut t = Sparse::new();
        assert_eq!(t.get(70_000), None);
        t.insert(70_000, 7);
        t.insert(3, 1);
        *t.entry(3, || 9) += 1;
        assert_eq!((t.get(70_000), t.get(3), t.get(4)), (Some(&7), Some(&2), None));
        assert_eq!(t.values().copied().collect::<Vec<_>>(), [2, 7]);
        assert_eq!(t.pages.iter().flatten().count(), 2);
    }

    #[test]
    fn a_changed_entry_is_changed_for_one_list() {
        let mut a = Entries::default();
        (0..200).for_each(|n| a.push(n));
        let mut b = a.clone();
        *b.change(130) = -1;
        b.push(200);
        b.replace(0, -2);
        assert_eq!((a.len(), a[130], a[0]), (200, 130, 0));
        assert_eq!((b.len(), b[130], b[0], b[200]), (201, -1, -2, 200));
        assert!(Arc::ptr_eq(&a.pages[1], &b.pages[1]), "a page nobody changed is shared");
        assert!(Arc::ptr_eq(&a.share(131), &b.share(131)), "and so is an entry beside a changed one");
        assert!(a.iter().copied().eq(0..200));
    }
}
