//! The object space: slot storage behind the handle table.

use crate::handle::Handle;
use crate::object::{GcObject, Tracer};
use alloc::boxed::Box;
use core::any::{Any, TypeId};
use alloc::vec::Vec;
use core::num::NonZeroU32;

/// One object's place in the table. There is one for every object there ever
/// was at once, so it holds nothing the object can be asked for.
pub(crate) struct Slot {
    /// Bumped on every reuse so stale handles fail validation.
    generation: NonZeroU32,
    /// [`MARKED`] during a collection, and above it how many times native code
    /// holds the object, which suppresses its collection.
    state: u32,
    object: Option<Box<dyn GcObject>>,
}

/// The mark phase has been here. Never set between collections.
const MARKED: u32 = 1;
/// One pin in [`Slot::state`].
const PIN: u32 = 2;
/// A table this long grows by half of itself rather than doubling.
const LONG_TABLE: usize = 1 << 15;

/// Storage for every live object, addressed by [`Handle`].
pub struct ObjectSpace {
    slots: Vec<Slot>,
    /// Indices of slots whose object has been freed.
    free_list: Vec<u32>,
    live_bytes: usize,
    live_count: usize,
    /// What the mark phase under way has found: `live_bytes` once it is over.
    marked_bytes: usize,
    /// Hard ceiling on slots, for a fixed heap. `None` means grow on demand.
    limit: Option<usize>,
    /// Which shard of a sharded heap this is, and log2 of how many there are.
    ///
    /// A handle's index carries its shard in the low `shift` bits, so finding
    /// the space that owns a handle is a mask, and a handle presented to the
    /// wrong space fails validation rather than naming a stranger's slot.
    /// Both zero for an unsharded space, where encoding is the identity.
    #[cfg(feature = "threads")]
    shard: u32,
    #[cfg(feature = "threads")]
    shift: u32,
}

impl Default for ObjectSpace {
    fn default() -> Self {
        Self::new()
    }
}

impl ObjectSpace {
    pub fn new() -> Self {
        Self {
            slots: Vec::new(),
            free_list: Vec::new(),
            live_bytes: 0,
            live_count: 0,
            marked_bytes: 0,
            limit: None,
            #[cfg(feature = "threads")]
            shard: 0,
            #[cfg(feature = "threads")]
            shift: 0,
        }
    }

    /// Shard `shard` of `1 << shift`.
    #[cfg(feature = "threads")]
    pub(crate) fn shard(shard: u32, shift: u32) -> Self {
        debug_assert!(shard < (1 << shift));
        let mut space = Self::new();
        space.shard = shard;
        space.shift = shift;
        space
    }

    /// A slot number as the handle spells it.
    #[inline]
    fn encode(&self, local: u32) -> u32 {
        #[cfg(feature = "threads")]
        {
            (local << self.shift) | self.shard
        }
        #[cfg(not(feature = "threads"))]
        {
            local
        }
    }

    /// The slot a handle names in *this* space, or `None` if it is another
    /// shard's.
    #[inline]
    fn local(&self, handle: Handle) -> Option<usize> {
        let index = handle.index();
        #[cfg(feature = "threads")]
        if self.shift != 0 {
            let mask = (1usize << self.shift) - 1;
            if index & mask != self.shard as usize {
                return None;
            }
            return Some(index >> self.shift);
        }
        Some(index)
    }

    /// Pre-reserves capacity, useful on embedded targets where the heap size is
    /// fixed up front.
    pub fn with_capacity(slots: usize) -> Self {
        let mut space = Self::new();
        space.slots = Vec::with_capacity(slots);
        space.free_list = Vec::with_capacity(slots / 4);
        space
    }

    /// Pre-reserves capacity *and* refuses to exceed it.
    ///
    /// Reserving alone is only a performance hint — the vector still grows on
    /// demand, which on a microcontroller means quietly running past the RAM
    /// that was budgeted. A fixed heap has to be able to say no.
    pub fn fixed(slots: usize) -> Self {
        let mut space = Self::with_capacity(slots);
        space.limit = Some(slots);
        space
    }

    /// The hard ceiling on slots, if there is one.
    #[inline]
    pub fn limit(&self) -> Option<usize> {
        self.limit
    }

    /// Whether another object would fit without growing past the limit.
    #[inline]
    pub fn has_room(&self) -> bool {
        match self.limit {
            Some(limit) => !self.free_list.is_empty() || self.slots.len() < limit,
            None => true,
        }
    }

    #[inline]
    pub fn live_bytes(&self) -> usize {
        self.live_bytes
    }

    #[inline]
    pub fn live_count(&self) -> usize {
        self.live_count
    }

    #[inline]
    pub fn slot_capacity(&self) -> usize {
        self.slots.len()
    }

    /// Allocates an object and returns its handle.
    pub fn alloc(&mut self, object: Box<dyn GcObject>) -> Handle {
        self.try_alloc(object).expect("heap exhausted; call try_alloc on a fixed heap")
    }

    /// Allocates, or reports that a fixed heap is full.
    ///
    /// Only a heap built with [`Self::fixed`] can answer `None`; an unbounded
    /// one always succeeds or aborts on the host allocator.
    pub fn try_alloc(&mut self, object: Box<dyn GcObject>) -> Option<Handle> {
        if !self.has_room() {
            return None;
        }
        Some(self.alloc_unchecked(object))
    }

    fn alloc_unchecked(&mut self, object: Box<dyn GcObject>) -> Handle {
        let bytes = object.size_hint();
        self.live_bytes += bytes;
        self.live_count += 1;

        if let Some(index) = self.free_list.pop() {
            let slot = &mut self.slots[index as usize];
            // Reusing a slot invalidates every handle that pointed at it.
            slot.generation = slot.generation.checked_add(1).unwrap_or(NonZeroU32::MIN);
            slot.object = Some(object);
            slot.state = 0;
            let generation = slot.generation;
            return Handle::new(self.encode(index), generation);
        }

        let index = self.slots.len() as u32;
        let generation = NonZeroU32::MIN;
        let length = self.slots.len();
        if length >= LONG_TABLE && length == self.slots.capacity() {
            // The old table and the new one exist together while it moves.
            self.slots.reserve_exact(length / 2);
        }
        self.slots.push(Slot { generation, state: 0, object: Some(object) });
        Handle::new(self.encode(index), generation)
    }

    #[inline]
    fn slot(&self, handle: Handle) -> Option<&Slot> {
        if handle.is_null() {
            return None;
        }
        let slot = self.slots.get(self.local(handle)?)?;
        (slot.generation.get() == handle.generation() && slot.object.is_some()).then_some(slot)
    }

    #[inline]
    fn slot_mut(&mut self, handle: Handle) -> Option<&mut Slot> {
        if handle.is_null() {
            return None;
        }
        let want_generation = handle.generation();
        let local = self.local(handle)?;
        let slot = self.slots.get_mut(local)?;
        (slot.generation.get() == want_generation && slot.object.is_some()).then_some(slot)
    }

    /// True when the handle still refers to a live object.
    #[inline]
    pub fn is_valid(&self, handle: Handle) -> bool {
        self.slot(handle).is_some()
    }

    /// The handle now in the place `handle` says, whatever its generation:
    /// what finds an object again by [`Handle::place`] alone.
    pub fn now_at(&self, handle: Handle) -> Option<Handle> {
        if handle.is_null() {
            return None;
        }
        let slot = self.slots.get(self.local(handle)?)?;
        slot.object.is_some().then(|| Handle::new(handle.index() as u32, slot.generation))
    }

    /// Borrows an object.
    #[inline]
    pub fn get(&self, handle: Handle) -> Option<&dyn GcObject> {
        self.slot(handle)?.object.as_deref()
    }

    /// Mutably borrows an object.
    #[inline]
    pub fn get_mut(&mut self, handle: Handle) -> Option<&mut (dyn GcObject + 'static)> {
        self.slot_mut(handle)?.object.as_deref_mut()
    }

    /// Borrows an object as a concrete type.
    #[inline]
    pub fn get_as<T: GcObject>(&self, handle: Handle) -> Option<&T> {
        let object = self.get(handle)?;
        // Every field and element a program touches comes through here, so the
        // object is asked once what it is, not first for itself as an `Any`.
        // SAFETY: it says it is a `T`.
        (Any::type_id(object) == TypeId::of::<T>()).then(|| unsafe { &*(object as *const dyn GcObject as *const T) })
    }

    /// Mutably borrows an object as a concrete type.
    #[inline]
    pub fn get_as_mut<T: GcObject>(&mut self, handle: Handle) -> Option<&mut T> {
        let object = self.get_mut(handle)?;
        // SAFETY: as above.
        (Any::type_id(&*object) == TypeId::of::<T>()).then(|| unsafe { &mut *(object as *mut dyn GcObject as *mut T) })
    }

    /// Pins an object so the collector will not reclaim it. Used while native
    /// code holds a reference across a P/Invoke boundary.
    pub fn pin(&mut self, handle: Handle) -> bool {
        match self.slot_mut(handle) {
            Some(s) => {
                s.state = s.state.saturating_add(PIN);
                true
            }
            None => false,
        }
    }

    /// Releases one pin.
    pub fn unpin(&mut self, handle: Handle) -> bool {
        match self.slot_mut(handle) {
            Some(s) => {
                s.state = s.state.saturating_sub(PIN);
                true
            }
            None => false,
        }
    }

    pub fn is_pinned(&self, handle: Handle) -> bool {
        self.slot(handle).is_some_and(|s| s.state >= PIN)
    }

    // -- collector-facing operations ----------------------------------------

    /// Marks what `handle` names, and the first time hands on what it refers
    /// to. Null and stale handles name nothing.
    pub(crate) fn mark(&mut self, handle: Handle, tracer: &mut Tracer) {
        let Some(slot) = self.slot_mut(handle) else { return };
        if slot.state & MARKED != 0 {
            return;
        }
        slot.state |= MARKED;
        let Some(object) = &slot.object else { return };
        object.trace(tracer);
        // Asked now rather than remembered from its allocation: a list is
        // empty then, and may be most of the heap today.
        let bytes = object.size_hint();
        self.marked_bytes += bytes;
    }

    /// Handles of every pinned object, which are implicit roots.
    pub(crate) fn pinned_handles(&self) -> Vec<Handle> {
        self.slots
            .iter()
            .enumerate()
            .filter(|(_, s)| s.state >= PIN && s.object.is_some())
            .map(|(i, s)| Handle::new(self.encode(i as u32), s.generation))
            .collect()
    }

    /// Frees every unmarked slot, and clears the marks for the next time.
    /// Returns (objects freed, bytes freed).
    pub(crate) fn sweep(&mut self) -> (usize, usize) {
        let mut freed = 0usize;
        let mut bytes = 0usize;
        for (index, slot) in self.slots.iter_mut().enumerate() {
            if slot.state & MARKED != 0 {
                slot.state &= !MARKED;
            } else if let Some(object) = slot.object.take() {
                bytes += object.size_hint();
                freed += 1;
                self.free_list.push(index as u32);
            }
        }
        self.live_bytes = core::mem::take(&mut self.marked_bytes);
        self.live_count = self.live_count.saturating_sub(freed);
        (freed, bytes)
    }

    /// Iterates live handles. Order is unspecified.
    pub fn iter_handles(&self) -> impl Iterator<Item = Handle> + '_ {
        self.slots
            .iter()
            .enumerate()
            .filter(|(_, s)| s.object.is_some())
            .map(|(i, s)| Handle::new(self.encode(i as u32), s.generation))
    }
}

/// The space among `spaces` that owns `handle`.
///
/// `spaces` is either one unsharded space or every shard of a heap, in shard
/// order — the two shapes a collector is handed — so the shard is the low bits
/// of the index and finding it is a mask.
#[inline]
pub(crate) fn route<'a>(spaces: &'a mut [&mut ObjectSpace], handle: Handle) -> Option<&'a mut ObjectSpace> {
    if handle.is_null() {
        return None;
    }
    let n = spaces.len();
    let i = if n == 1 { 0 } else { handle.index() & (n - 1) };
    spaces.get_mut(i).map(|s| &mut **s)
}

impl core::fmt::Debug for ObjectSpace {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        f.debug_struct("ObjectSpace")
            .field("live_count", &self.live_count)
            .field("live_bytes", &self.live_bytes)
            .field("slots", &self.slots.len())
            .field("free", &self.free_list.len())
            .finish()
    }
}

#[cfg(test)]
mod fixed_tests {
    use super::*;

    struct Blob;
    impl GcObject for Blob {
        fn trace(&self, _t: &mut Tracer) {}
        fn size_hint(&self) -> usize {
            8
        }
        fn type_name(&self) -> &str {
            "blob"
        }
        fn as_any(&self) -> &dyn core::any::Any {
            self
        }
        fn as_any_mut(&mut self) -> &mut dyn core::any::Any {
            self
        }
    }

    #[test]
    fn a_fixed_space_refuses_to_grow_past_its_ceiling() {
        let mut space = ObjectSpace::fixed(3);
        assert_eq!(space.limit(), Some(3));
        for i in 0..3 {
            assert!(space.try_alloc(Box::new(Blob)).is_some(), "slot {i} should fit");
        }
        assert!(!space.has_room());
        assert!(
            space.try_alloc(Box::new(Blob)).is_none(),
            "a fixed heap must say no rather than growing past its budget"
        );
    }

    #[test]
    fn an_unbounded_space_never_refuses() {
        let mut space = ObjectSpace::new();
        assert_eq!(space.limit(), None);
        for _ in 0..64 {
            assert!(space.try_alloc(Box::new(Blob)).is_some());
        }
        assert!(space.has_room());
    }
}
